using FrameForge.Application.Abstractions;
using FrameForge.Infrastructure.Storage;

namespace FrameForge.Infrastructure.Logging;

public sealed class LoggingService : ILoggingService
{
    private readonly Lock _lock = new();
    public string LogDirectory { get; }

    public LoggingService(string? logDirectory = null)
    {
        LogDirectory = string.IsNullOrWhiteSpace(logDirectory)
            ? Path.Combine(AppPaths.GetDataDirectory(), "logs")
            : logDirectory;
        Directory.CreateDirectory(LogDirectory);
        PruneOldLogs();
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? ex = null)
    {
        string full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", full);
    }

    private void Write(string level, string message)
    {
        string file = Path.Combine(LogDirectory, $"frameforge-{DateTime.UtcNow:yyyyMMdd}.log");
        string line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
        lock (_lock)
        {
            try
            {
                File.AppendAllText(file, line);
            }
            catch
            {
                // Never crash app due to logging failure
            }
        }
    }

    private void PruneOldLogs()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(LogDirectory, "frameforge-*.log"))
            {
                var info = new FileInfo(file);
                if (DateTime.UtcNow - info.LastWriteTimeUtc > TimeSpan.FromDays(14))
                    File.Delete(file);
            }
        }
        catch
        {
            // Best-effort log pruning
        }
    }
}
