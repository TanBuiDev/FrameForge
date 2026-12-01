using System.Globalization;
using System.Text.RegularExpressions;
using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;

namespace FrameForge.Multimedia.Editing;

/// <summary>
/// Scene-change, silence, and black-frame detection using FFmpeg filters.
/// Regex and interval parsing ported from LosslessCut (src/main/ffmpegUtil.ts & src/main/ffmpeg.ts).
/// </summary>
public sealed partial class DetectionService : IDetectionService
{
    private readonly IProcessRunner _processRunner;

    [GeneratedRegex(@"^\[Parsed_blackdetect_\d+ @ (?:0x)?[0-9a-fA-F]+\] black_start:([\d.]+) black_end:([\d.]+) black_duration:[\d.]+")]
    private static partial Regex BlackDetectRegex();

    [GeneratedRegex(@"^\[Parsed_silencedetect_\d+ @ (?:0x)?[0-9a-fA-F]+\] silence_end: ([\d.]+)[|\s]+silence_duration: ([\d.]+)")]
    private static partial Regex SilenceDetectRegex();

    [GeneratedRegex(@"^frame:\d+\s+pts:\d+\s+pts_time:([\d.]+)")]
    private static partial Regex ScenePtsRegex();

    public DetectionService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<DetectionInterval>> DetectAsync(
        string filePath,
        DetectionKind kind,
        TimeSpan totalDuration,
        double threshold,
        double minDurationSeconds,
        int? streamIndex,
        string ffmpegPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string nullSink = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        var intervals = new List<DetectionInterval>();
        double? lastSceneTime = null;

        IReadOnlyList<string> args = kind switch
        {
            DetectionKind.SceneChanges =>
            [
                "-hide_banner", "-nostats", "-progress", "pipe:1",
                "-i", filePath,
                "-map", streamIndex.HasValue ? $"0:{streamIndex.Value}" : "0:v:0",
                "-filter:v", $"select='gt(scene,{threshold.ToString("0.###", CultureInfo.InvariantCulture)})',metadata=print:file=-:direct=1",
                "-f", "null", nullSink
            ],
            DetectionKind.BlackFrames =>
            [
                "-hide_banner", "-nostats", "-progress", "pipe:1",
                "-i", filePath,
                "-map", streamIndex.HasValue ? $"0:{streamIndex.Value}" : "0:v:0",
                "-filter:v", $"blackdetect=d={minDurationSeconds.ToString("0.##", CultureInfo.InvariantCulture)}:pic_th={threshold.ToString("0.##", CultureInfo.InvariantCulture)}",
                "-f", "null", nullSink
            ],
            DetectionKind.Silence =>
            [
                "-hide_banner", "-nostats", "-progress", "pipe:1",
                "-i", filePath,
                "-map", streamIndex.HasValue ? $"0:{streamIndex.Value}" : "0:a:0",
                "-filter:a", $"silencedetect=n=-{Math.Abs(threshold).ToString("0.#", CultureInfo.InvariantCulture)}dB:d={minDurationSeconds.ToString("0.##", CultureInfo.InvariantCulture)}",
                "-f", "null", nullSink
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        var parser = new Parsing.ProgressParser(totalDuration, 1, 1, kind.ToString());

        var res = await _processRunner.RunStreamingAsync(
            ffmpegPath,
            args,
            onStdOutLine: line =>
            {
                if (kind == DetectionKind.SceneChanges)
                {
                    var m = ScenePtsRegex().Match(line);
                    if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double t))
                    {
                        double start = lastSceneTime ?? 0;
                        if (t > start)
                        {
                            intervals.Add(new DetectionInterval
                            {
                                Start = TimeSpan.FromSeconds(start),
                                End = TimeSpan.FromSeconds(t),
                                Label = $"Scene {intervals.Count + 1}"
                            });
                        }
                        lastSceneTime = t;
                        return;
                    }
                }

                var snap = parser.FeedLine(line);
                if (snap is not null) progress?.Report(snap.Percentage);
            },
            onStdErrLine: line =>
            {
                if (kind == DetectionKind.BlackFrames)
                {
                    var parsed = ParseBlackDetectLine(line);
                    if (parsed.HasValue)
                    {
                        intervals.Add(new DetectionInterval
                        {
                            Start = TimeSpan.FromSeconds(parsed.Value.Start),
                            End = TimeSpan.FromSeconds(parsed.Value.End),
                            Label = $"Black {intervals.Count + 1}"
                        });
                    }
                }
                else if (kind == DetectionKind.Silence)
                {
                    var parsed = ParseSilenceDetectLine(line);
                    if (parsed.HasValue)
                    {
                        intervals.Add(new DetectionInterval
                        {
                            Start = TimeSpan.FromSeconds(parsed.Value.Start),
                            End = TimeSpan.FromSeconds(parsed.Value.End),
                            Label = $"Silence {intervals.Count + 1}"
                        });
                    }
                }
            },
            allowGracefulQuit: false,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (res.WasCancelled || cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException("Quá trình phân tích đã bị hủy.", cancellationToken);

        if (kind == DetectionKind.SceneChanges && lastSceneTime.HasValue && totalDuration.TotalSeconds > lastSceneTime.Value)
        {
            intervals.Add(new DetectionInterval
            {
                Start = TimeSpan.FromSeconds(lastSceneTime.Value),
                End = totalDuration,
                Label = $"Scene {intervals.Count + 1}"
            });
        }

        progress?.Report(100);
        return intervals;
    }

    /// <summary>
    /// Ported from LosslessCut parseBlackDetectLine (src/main/ffmpegUtil.ts:25).
    /// </summary>
    public static (double Start, double End)? ParseBlackDetectLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var match = BlackDetectRegex().Match(line);
        if (!match.Success) return null;

        if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double start)
            && double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double end)
            && double.IsFinite(start) && double.IsFinite(end) && start >= 0 && end > start)
        {
            return (start, end);
        }
        return null;
    }

    /// <summary>
    /// Ported from LosslessCut parseSilenceDetectLine (src/main/ffmpegUtil.ts:31).
    /// </summary>
    public static (double Start, double End)? ParseSilenceDetectLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var match = SilenceDetectRegex().Match(line);
        if (!match.Success) return null;

        if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double end)
            && double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double dur)
            && double.IsFinite(end) && double.IsFinite(dur) && end > 0)
        {
            double start = Math.Max(0, end - dur);
            return end > start ? (start, end) : null;
        }
        return null;
    }
}
