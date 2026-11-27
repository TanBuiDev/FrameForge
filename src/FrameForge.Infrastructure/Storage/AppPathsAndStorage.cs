using System.Text.Json;
using System.Text.Json.Serialization;
using FrameForge.Application.Abstractions;
using FrameForge.Domain.Enums;

namespace FrameForge.Infrastructure.Storage;

public static class AppPaths
{
    public static string GetDataDirectory()
    {
        string portableMarker = Path.Combine(AppContext.BaseDirectory, "portable.mode");
        if (File.Exists(portableMarker))
        {
            string portableData = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(portableData);
            return portableData;
        }

        string appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FrameForge");
        Directory.CreateDirectory(appData);
        return appData;
    }

    public static string GetTempWorkDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "FrameForge");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetThumbnailDirectory()
    {
        string dir = Path.Combine(GetTempWorkDirectory(), "thumbnails");
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public sealed class JsonFileStore : IJsonFileStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string DataDirectory { get; }

    public JsonFileStore(string? dataDirectory = null)
    {
        DataDirectory = string.IsNullOrWhiteSpace(dataDirectory) ? AppPaths.GetDataDirectory() : dataDirectory;
        Directory.CreateDirectory(DataDirectory);
    }

    public async Task<T> LoadAsync<T>(string fileName, Func<T> defaultFactory, CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(DataDirectory, fileName);
        if (!File.Exists(path))
            return defaultFactory();

        try
        {
            await using var stream = File.OpenRead(path);
            var data = await JsonSerializer.DeserializeAsync<T>(stream, SerializerOptions, cancellationToken).ConfigureAwait(false);
            return data ?? defaultFactory();
        }
        catch
        {
            return defaultFactory();
        }
    }

    public async Task SaveAsync<T>(string fileName, T data, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(DataDirectory);
        string targetPath = Path.Combine(DataDirectory, fileName);
        string tempPath = Path.Combine(DataDirectory, $".{fileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, data, SerializerOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}

public sealed class TempFileManager : ITempFileManager
{
    private readonly string _workDirectory;

    public TempFileManager(string? workDirectory = null)
    {
        _workDirectory = string.IsNullOrWhiteSpace(workDirectory) ? AppPaths.GetTempWorkDirectory() : workDirectory;
        Directory.CreateDirectory(_workDirectory);
    }

    public string CreateTempVideoPath(string outputDirectory, string extension)
    {
        string targetDir = string.IsNullOrWhiteSpace(outputDirectory) ? _workDirectory : outputDirectory;
        Directory.CreateDirectory(targetDir);
        string ext = extension.StartsWith('.') ? extension : $".{extension}";
        return Path.Combine(targetDir, $".frameforge_tmp_{Guid.NewGuid():N}{ext}");
    }

    public string CreatePassLogPrefix()
    {
        string passDir = Path.Combine(_workDirectory, "passlogs");
        Directory.CreateDirectory(passDir);
        return Path.Combine(passDir, $"ff2pass_{Guid.NewGuid():N}");
    }

    public string ResolveOutputPath(
        string inputFilePath,
        string? customOutputDirectory,
        string suffix,
        string extension,
        ConflictPolicy conflictPolicy)
    {
        string sourceDir = Path.GetDirectoryName(inputFilePath) ?? Environment.CurrentDirectory;
        string targetDir = string.IsNullOrWhiteSpace(customOutputDirectory) ? sourceDir : customOutputDirectory;
        Directory.CreateDirectory(targetDir);

        string baseName = Path.GetFileNameWithoutExtension(inputFilePath);
        string safeSuffix = string.IsNullOrWhiteSpace(suffix) ? "_compressed" : suffix;
        string ext = extension.StartsWith('.') ? extension : $".{extension}";

        string candidate = Path.Combine(targetDir, $"{baseName}{safeSuffix}{ext}");

        // Never overwrite source file under any circumstance
        string normalizedSource = Path.GetFullPath(inputFilePath);
        int counter = 2;
        while (string.Equals(Path.GetFullPath(candidate), normalizedSource, StringComparison.OrdinalIgnoreCase)
               || File.Exists(candidate))
        {
            candidate = Path.Combine(targetDir, $"{baseName}{safeSuffix} ({counter}){ext}");
            counter++;
        }

        return candidate;
    }

    public void SafeDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    public void CleanupPassLogs(string? passLogPrefix)
    {
        if (string.IsNullOrWhiteSpace(passLogPrefix)) return;
        try
        {
            string? dir = Path.GetDirectoryName(passLogPrefix);
            string filePrefix = Path.GetFileName(passLogPrefix);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

            foreach (string file in Directory.EnumerateFiles(dir, $"{filePrefix}*"))
            {
                SafeDeleteFile(file);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    public void CleanupStaleTempFiles()
    {
        try
        {
            string passDir = Path.Combine(_workDirectory, "passlogs");
            if (Directory.Exists(passDir))
            {
                foreach (string file in Directory.EnumerateFiles(passDir))
                {
                    var info = new FileInfo(file);
                    if (DateTime.UtcNow - info.LastWriteTimeUtc > TimeSpan.FromHours(1))
                        SafeDeleteFile(file);
                }
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}

public sealed class DiskSpaceChecker : IDiskSpaceChecker
{
    public bool HasSufficientSpace(string targetDirectory, long requiredBytes, out long availableBytes)
    {
        availableBytes = 0;
        try
        {
            string fullPath = Path.GetFullPath(targetDirectory);
            string? root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root))
                return true;

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
                return false;

            availableBytes = drive.AvailableFreeSpace;
            // Require at least requested bytes + 100 MB safety buffer
            return availableBytes >= requiredBytes + 100_000_000L;
        }
        catch
        {
            return true;
        }
    }
}
