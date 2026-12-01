using System.Globalization;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Multimedia.Commands;

public static class FFmpegCommandBuilder
{
    public static IReadOnlyList<string> BuildPass1Arguments(EncodingPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        string nullSink = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";

        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats"
        };

        if (plan.SourceStart is { Ticks: > 0 })
        {
            args.Add("-ss");
            args.Add(plan.SourceStart.Value.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture));
        }

        args.Add("-i");
        args.Add(plan.InputFilePath);

        if (plan.SourceDuration is { Ticks: > 0 })
        {
            args.Add("-t");
            args.Add(plan.SourceDuration.Value.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture));
        }

        AppendVideoFilterAndFps(args, plan);
        AppendVideoCodecAndRateControl(args, plan, passNumber: 1);

        args.Add("-an");
        args.Add("-f");
        args.Add("null");
        args.Add(nullSink);

        return args;
    }

    public static IReadOnlyList<string> BuildOutputArguments(EncodingPlan plan, int? passNumber = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats"
        };

        if (plan.SourceStart is { Ticks: > 0 })
        {
            args.Add("-ss");
            args.Add(plan.SourceStart.Value.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture));
        }

        args.Add("-i");
        args.Add(plan.InputFilePath);

        if (plan.SourceDuration is { Ticks: > 0 })
        {
            args.Add("-t");
            args.Add(plan.SourceDuration.Value.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture));
        }

        if (plan.UseStreamCopy)
        {
            args.Add("-map");
            args.Add("0:v:0");
            if (!plan.StripAudio)
            {
                args.Add("-map");
                args.Add("0:a:0?");
            }
            args.Add("-c:v");
            args.Add("copy");
            if (plan.StripAudio)
            {
                args.Add("-an");
            }
            else
            {
                args.Add("-c:a");
                args.Add("copy");
            }
            AppendContainerFlags(args, plan.Container);
            args.Add(plan.TempOutputFilePath);
            return args;
        }

        // Map primary video and optional primary audio
        args.Add("-map");
        args.Add("0:v:0");
        if (!plan.StripAudio && !string.IsNullOrWhiteSpace(plan.AudioEncoder))
        {
            args.Add("-map");
            args.Add("0:a:0?");
        }

        AppendVideoFilterAndFps(args, plan);
        AppendVideoCodecAndRateControl(args, plan, passNumber);
        AppendAudioSettings(args, plan);
        AppendContainerFlags(args, plan.Container);

        args.Add(plan.TempOutputFilePath);
        return args;
    }

    private static void AppendVideoFilterAndFps(List<string> args, EncodingPlan plan)
    {
        var filters = new List<string>();
        if (plan.NeedsScaling && plan.OutputWidth > 0 && plan.OutputHeight > 0)
        {
            filters.Add($"scale={plan.OutputWidth}:{plan.OutputHeight}:flags=lanczos");
        }

        if (filters.Count > 0)
        {
            args.Add("-vf");
            args.Add(string.Join(",", filters));
        }

        if (plan.TargetFps.HasValue && plan.TargetFps.Value > 0)
        {
            args.Add("-fps_mode");
            args.Add("cfr");
            args.Add("-r");
            args.Add(plan.TargetFps.Value.ToString("0.##", CultureInfo.InvariantCulture));
        }
    }

    private static void AppendVideoCodecAndRateControl(List<string> args, EncodingPlan plan, int? passNumber)
    {
        args.Add("-c:v");
        args.Add(plan.VideoEncoder);

        if (!string.IsNullOrWhiteSpace(plan.PixelFormat))
        {
            args.Add("-pix_fmt");
            args.Add(plan.PixelFormat);
        }

        // Preserve sharp UI/screen colors (BT.709)
        if (plan.OptimizeForScreenText)
        {
            args.Add("-colorspace");
            args.Add("bt709");
            args.Add("-color_trc");
            args.Add("bt709");
            args.Add("-color_primaries");
            args.Add("bt709");
        }

        bool isX264 = plan.VideoEncoder.Equals("libx264", StringComparison.OrdinalIgnoreCase);
        bool isX265 = plan.VideoEncoder.Equals("libx265", StringComparison.OrdinalIgnoreCase);
        bool isNvenc = plan.VideoEncoder.Contains("nvenc", StringComparison.OrdinalIgnoreCase);
        bool isQsv = plan.VideoEncoder.Contains("qsv", StringComparison.OrdinalIgnoreCase);
        bool isAmf = plan.VideoEncoder.Contains("amf", StringComparison.OrdinalIgnoreCase);
        bool isSvtAv1 = plan.VideoEncoder.Equals("libsvtav1", StringComparison.OrdinalIgnoreCase);

        // Preset mapping per encoder family
        if (isX264 || isX265)
        {
            args.Add("-preset");
            args.Add(plan.EncoderPreset);
        }
        else if (isNvenc)
        {
            args.Add("-preset");
            args.Add(MapNvencPreset(plan.EncoderPreset));
        }
        else if (isQsv)
        {
            args.Add("-preset");
            args.Add(MapQsvPreset(plan.EncoderPreset));
        }
        else if (isSvtAv1)
        {
            args.Add("-preset");
            args.Add("6");
        }

        // Rate control
        if (plan.VideoBitrateBps is > 0)
        {
            string bitrateStr = $"{Math.Max(50, plan.VideoBitrateBps.Value / 1000)}k";
            args.Add("-b:v");
            args.Add(bitrateStr);

            if (isNvenc)
            {
                args.Add("-rc");
                args.Add("vbr");
                args.Add("-multipass");
                args.Add("fullres");
            }
            else if (isAmf)
            {
                args.Add("-rc");
                args.Add("vbr_peak");
            }

            if (plan.MaxRateBps is > 0 && plan.BufSizeBps is > 0)
            {
                args.Add("-maxrate");
                args.Add($"{Math.Max(60, plan.MaxRateBps.Value / 1000)}k");
                args.Add("-bufsize");
                args.Add($"{Math.Max(120, plan.BufSizeBps.Value / 1000)}k");
            }
        }
        else if (plan.Crf.HasValue)
        {
            if (isX264 || isX265 || isSvtAv1)
            {
                args.Add("-crf");
                args.Add(plan.Crf.Value.ToString(CultureInfo.InvariantCulture));
            }
            else if (isNvenc)
            {
                args.Add("-rc");
                args.Add("vbr");
                args.Add("-cq");
                args.Add(plan.Crf.Value.ToString(CultureInfo.InvariantCulture));
                args.Add("-b:v");
                args.Add("0");
            }
            else if (isQsv)
            {
                args.Add("-global_quality");
                args.Add(plan.Crf.Value.ToString(CultureInfo.InvariantCulture));
            }
            else if (isAmf)
            {
                args.Add("-rc");
                args.Add("cqp");
                args.Add("-qp_i");
                args.Add(plan.Crf.Value.ToString(CultureInfo.InvariantCulture));
                args.Add("-qp_p");
                args.Add(plan.Crf.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        // Two-pass flags
        if (passNumber.HasValue)
        {
            if (isX265)
            {
                string statsPath = $"{plan.PassLogPrefix}.x265.log".Replace("\\", "/").Replace(":", "\\:");
                args.Add("-x265-params");
                args.Add($"pass={passNumber.Value}:stats={statsPath}:log-level=error");
            }
            else
            {
                args.Add("-pass");
                args.Add(passNumber.Value.ToString(CultureInfo.InvariantCulture));
                args.Add("-passlogfile");
                args.Add(plan.PassLogPrefix);
            }
        }
        else if (isX265)
        {
            args.Add("-x265-params");
            args.Add("log-level=error");
        }
    }

    private static void AppendAudioSettings(List<string> args, EncodingPlan plan)
    {
        if (plan.StripAudio || string.IsNullOrWhiteSpace(plan.AudioEncoder))
        {
            args.Add("-an");
            return;
        }

        args.Add("-c:a");
        args.Add(plan.AudioEncoder);

        if (!plan.AudioEncoder.Equals("copy", StringComparison.OrdinalIgnoreCase) && plan.AudioBitrateBps > 0)
        {
            args.Add("-b:a");
            args.Add($"{Math.Max(32, plan.AudioBitrateBps / 1000)}k");
        }
    }

    private static void AppendContainerFlags(List<string> args, OutputContainer container)
    {
        if (container is OutputContainer.Mp4 or OutputContainer.Mov)
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }
    }

    private static string MapNvencPreset(string preset) => preset.ToLowerInvariant() switch
    {
        "ultrafast" or "superfast" or "veryfast" => "p2",
        "faster" or "fast" => "p4",
        "slow" or "slower" or "veryslow" => "p6",
        _ => "p5"
    };

    private static string MapQsvPreset(string preset) => preset.ToLowerInvariant() switch
    {
        "ultrafast" or "superfast" or "veryfast" => "veryfast",
        "faster" or "fast" => "faster",
        "slow" or "slower" or "veryslow" => "slow",
        _ => "medium"
    };
}
