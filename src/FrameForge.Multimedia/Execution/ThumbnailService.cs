using System.Globalization;
using FrameForge.Application.Abstractions;

namespace FrameForge.Multimedia.Execution;

public sealed class ThumbnailService : IThumbnailService
{
    private readonly IProcessRunner _processRunner;
    private readonly string _thumbnailDirectory;

    public ThumbnailService(IProcessRunner processRunner, string? thumbnailDirectory = null)
    {
        _processRunner = processRunner;
        _thumbnailDirectory = string.IsNullOrWhiteSpace(thumbnailDirectory)
            ? Path.Combine(Path.GetTempPath(), "FrameForge", "thumbnails")
            : thumbnailDirectory;
        Directory.CreateDirectory(_thumbnailDirectory);
    }

    public async Task<string?> GenerateThumbnailAsync(
        string filePath,
        TimeSpan duration,
        string ffmpegPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        double seekSec = duration.TotalSeconds > 2.0
            ? Math.Min(1.5, duration.TotalSeconds * 0.15)
            : 0.0;

        string outputPath = Path.Combine(_thumbnailDirectory, $"thumb_{Guid.NewGuid():N}.jpg");

        IReadOnlyList<string> args =
        [
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-ss", seekSec.ToString("F2", CultureInfo.InvariantCulture),
            "-i", filePath,
            "-frames:v", "1",
            "-vf", "scale=320:-2:flags=lanczos",
            "-q:v", "3",
            outputPath
        ];

        var result = await _processRunner.RunAsync(ffmpegPath, args, cancellationToken, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        if (result.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
        {
            return outputPath;
        }

        if (File.Exists(outputPath))
        {
            try { File.Delete(outputPath); } catch { }
        }
        return null;
    }
}
