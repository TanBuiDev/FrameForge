using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Abstractions;

public sealed record ProcessExecutionResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool WasCancelled);

public interface IProcessRunner
{
    Task<ProcessExecutionResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null);

    Task<ProcessExecutionResult> RunStreamingAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        Action<string>? onStdOutLine = null,
        Action<string>? onStdErrLine = null,
        bool allowGracefulQuit = false,
        CancellationToken cancellationToken = default,
        string? standardInputText = null);
}

public interface IFFmpegLocator
{
    (string? FFmpegPath, string? FFprobePath) Locate(string? customDirectory = null);
}

public interface IFFprobeService
{
    Task<MediaInfo> ProbeAsync(string filePath, string ffprobePath, CancellationToken cancellationToken = default);
}

public interface IThumbnailService
{
    Task<string?> GenerateThumbnailAsync(string filePath, TimeSpan duration, string ffmpegPath, CancellationToken cancellationToken = default);
}

public interface IEncoderDetectionService
{
    Task<FFmpegEnvironmentStatus> DetectEnvironmentAsync(string? customFFmpegDirectory = null, bool forceRefresh = false, CancellationToken cancellationToken = default);
}

public interface IFFmpegService
{
    Task<ProcessExecutionResult> ExecutePlanAsync(
        EncodingPlan plan,
        TimeSpan expectedDuration,
        string ffmpegPath,
        IProgress<EncodingProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IOutputValidator
{
    Task<ValidationResult> ValidateAsync(
        string outputPath,
        MediaInfo sourceInfo,
        string ffprobePath,
        long? hardLimitBytes,
        CancellationToken cancellationToken = default);
}

public interface ITempFileManager
{
    string CreateTempVideoPath(string outputDirectory, string extension);
    string CreatePassLogPrefix();
    string ResolveOutputPath(string inputFilePath, string? customOutputDirectory, string suffix, string extension, ConflictPolicy conflictPolicy);
    void SafeDeleteFile(string? path);
    void CleanupPassLogs(string? passLogPrefix);
    void CleanupStaleTempFiles();
}

public interface IDiskSpaceChecker
{
    bool HasSufficientSpace(string targetDirectory, long requiredBytes, out long availableBytes);
}

public interface IShellService
{
    void OpenFile(string path);
    void OpenFolderAndSelectFile(string path);
    void OpenUrl(string url);
}

public interface ILoggingService
{
    string LogDirectory { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
}

public interface IJsonFileStore
{
    string DataDirectory { get; }
    Task<T> LoadAsync<T>(string fileName, Func<T> defaultFactory, CancellationToken cancellationToken = default);
    Task SaveAsync<T>(string fileName, T data, CancellationToken cancellationToken = default);
}
