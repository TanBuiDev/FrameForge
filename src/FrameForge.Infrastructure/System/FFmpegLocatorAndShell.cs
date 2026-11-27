using System.Diagnostics;
using FrameForge.Application.Abstractions;

namespace FrameForge.Infrastructure.System;

public sealed class FFmpegLocator : IFFmpegLocator
{
    public (string? FFmpegPath, string? FFprobePath) Locate(string? customDirectory = null)
    {
        var candidateDirs = new List<string>();

        if (!string.IsNullOrWhiteSpace(customDirectory))
        {
            candidateDirs.Add(customDirectory);
            candidateDirs.Add(Path.Combine(customDirectory, "bin"));
        }

        // Bundled or portable side-by-side directory
        candidateDirs.Add(AppContext.BaseDirectory);
        candidateDirs.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg"));
        candidateDirs.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg", "bin"));
        candidateDirs.Add(Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", "bin"));

        // System & User PATH (refreshed from registry on Windows in case installed during session)
        string? envPath = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            candidateDirs.AddRange(envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        if (OperatingSystem.IsWindows())
        {
            string winGetLinks = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WinGet", "Links");
            candidateDirs.Add(winGetLinks);
        }

        string? ffmpeg = null;
        string? ffprobe = null;

        foreach (string dir in candidateDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;

            if (ffmpeg is null)
            {
                string candidate = Path.Combine(dir, "ffmpeg.exe");
                if (File.Exists(candidate)) ffmpeg = candidate;
            }

            if (ffprobe is null)
            {
                string candidate = Path.Combine(dir, "ffprobe.exe");
                if (File.Exists(candidate)) ffprobe = candidate;
            }

            if (ffmpeg is not null && ffprobe is not null)
                break;
        }

        return (ffmpeg, ffprobe);
    }
}

public sealed class ShellService : IShellService
{
    public void OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    public void OpenFolderAndSelectFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true
            });
        }
        else if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
    }

    public void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }
}
