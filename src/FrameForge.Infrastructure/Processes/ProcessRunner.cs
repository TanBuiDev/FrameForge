using System.Diagnostics;
using System.Text;
using FrameForge.Application.Abstractions;

namespace FrameForge.Infrastructure.Processes;

public sealed class ProcessRunner : IProcessRunner, IDisposable
{
    private readonly Win32JobObject _jobObject = new();

    public async Task<ProcessExecutionResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        using var timeoutCts = timeout.HasValue
            ? new CancellationTokenSource(timeout.Value)
            : new CancellationTokenSource();
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        var result = await RunStreamingAsync(
            fileName,
            arguments,
            line => stdout.AppendLine(line),
            line => stderr.AppendLine(line),
            allowGracefulQuit: false,
            linkedCts.Token);

        return result with
        {
            StandardOutput = stdout.ToString(),
            StandardError = stderr.ToString()
        };
    }

    public async Task<ProcessExecutionResult> RunStreamingAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        Action<string>? onStdOutLine = null,
        Action<string>? onStdErrLine = null,
        bool allowGracefulQuit = false,
        CancellationToken cancellationToken = default,
        string? standardInputText = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = allowGracefulQuit || standardInputText is not null,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Không thể khởi chạy tiến trình: {fileName}");
        }

        _jobObject.AssignProcess(process);

        if (standardInputText is not null)
        {
            // Write UTF-8 without BOM and close stdin so FFmpeg concat demuxer receives EOF
            await using var writer = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: false);
            await writer.WriteAsync(standardInputText.AsMemory(), cancellationToken).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        var stdoutBuffer = new StringBuilder();
        var stderrBuffer = new StringBuilder();

        // Read stdout and stderr asynchronously on independent tasks to prevent buffer deadlocks
        Task readStdOutTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (onStdOutLine is not null)
                    onStdOutLine(line);
                else
                    stdoutBuffer.AppendLine(line);
            }
        }, CancellationToken.None);

        Task readStdErrTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                stderrBuffer.AppendLine(line);
                onStdErrLine?.Invoke(line);
            }
        }, CancellationToken.None);

        bool wasCancelled = false;
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            await TerminateProcessAsync(process, allowGracefulQuit).ConfigureAwait(false);
        }

        try
        {
            await Task.WhenAll(readStdOutTask, readStdErrTask).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch
        {
            // Ignore stream flush timeout on force-killed processes
        }

        int exitCode = -1;
        try
        {
            if (process.HasExited)
                exitCode = process.ExitCode;
        }
        catch
        {
            // Ignore if process handle was already released
        }

        return new ProcessExecutionResult(
            ExitCode: exitCode,
            StandardOutput: stdoutBuffer.ToString(),
            StandardError: stderrBuffer.ToString(),
            WasCancelled: wasCancelled);
    }

    private static async Task TerminateProcessAsync(Process process, bool allowGracefulQuit)
    {
        try
        {
            if (process.HasExited) return;

            if (allowGracefulQuit)
            {
                try
                {
                    await process.StandardInput.WriteLineAsync("q").ConfigureAwait(false);
                    await process.StandardInput.FlushAsync().ConfigureAwait(false);
                    using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                    if (process.HasExited) return;
                }
                catch
                {
                    // Fall through to hard kill
                }
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                using var killCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await process.WaitForExitAsync(killCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Process may have exited concurrently
        }
    }

    public void Dispose()
    {
        _jobObject.Dispose();
    }
}
