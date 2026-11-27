using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;
using FrameForge.Multimedia.Commands;
using FrameForge.Multimedia.Parsing;

namespace FrameForge.Multimedia.Execution;

public sealed class FFmpegService : IFFmpegService
{
    private readonly IProcessRunner _processRunner;

    public FFmpegService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<ProcessExecutionResult> ExecutePlanAsync(
        EncodingPlan plan,
        TimeSpan expectedDuration,
        string ffmpegPath,
        IProgress<EncodingProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (plan.UseTwoPass)
        {
            var pass1Args = FFmpegCommandBuilder.BuildPass1Arguments(plan);
            var pass1Result = await ExecutePassAsync(
                ffmpegPath, pass1Args, expectedDuration, 1, 2, plan.VideoEncoder, progress, cancellationToken).ConfigureAwait(false);

            if (pass1Result.WasCancelled || pass1Result.ExitCode != 0)
            {
                return pass1Result;
            }

            var pass2Args = FFmpegCommandBuilder.BuildOutputArguments(plan, passNumber: 2);
            return await ExecutePassAsync(
                ffmpegPath, pass2Args, expectedDuration, 2, 2, plan.VideoEncoder, progress, cancellationToken).ConfigureAwait(false);
        }

        var singleArgs = FFmpegCommandBuilder.BuildOutputArguments(plan, passNumber: null);
        return await ExecutePassAsync(
            ffmpegPath, singleArgs, expectedDuration, 1, 1, plan.VideoEncoder, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ProcessExecutionResult> ExecutePassAsync(
        string ffmpegPath,
        IReadOnlyList<string> arguments,
        TimeSpan expectedDuration,
        int passNumber,
        int totalPasses,
        string encoderName,
        IProgress<EncodingProgress>? progress,
        CancellationToken cancellationToken)
    {
        var parser = new ProgressParser(expectedDuration, passNumber, totalPasses, encoderName);

        return await _processRunner.RunStreamingAsync(
            ffmpegPath,
            arguments,
            onStdOutLine: line =>
            {
                var snapshot = parser.FeedLine(line);
                if (snapshot is not null)
                {
                    progress?.Report(snapshot);
                }
            },
            onStdErrLine: null,
            allowGracefulQuit: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
