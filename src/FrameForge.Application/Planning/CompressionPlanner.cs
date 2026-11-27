using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Planning;

public sealed class CompressionPlanner
{
    private readonly ITempFileManager _tempFileManager;

    public CompressionPlanner(ITempFileManager tempFileManager)
    {
        _tempFileManager = tempFileManager;
    }

    public EncodingPlan CreatePlan(
        MediaInfo source,
        CompressionPreset preset,
        FFmpegEnvironmentStatus environment,
        AppSettings settings,
        string? customOutputDirectory = null,
        long? overrideVideoBitrateBps = null,
        int attemptNumber = 1,
        bool forceCpuFallback = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(settings);

        string extension = CompatibilityChecker.GetFileExtension(preset.Container);
        string? effectiveOutputDir = !string.IsNullOrWhiteSpace(customOutputDirectory)
            ? customOutputDirectory
            : (settings.UseSourceDirectoryForOutput ? null : settings.CustomOutputDirectory);

        string finalOutputPath = _tempFileManager.ResolveOutputPath(
            source.FilePath,
            effectiveOutputDir,
            preset.OutputSuffix,
            extension,
            settings.ConflictPolicy);

        string outputDirectory = Path.GetDirectoryName(finalOutputPath) ?? Path.GetDirectoryName(source.FilePath) ?? Environment.CurrentDirectory;
        string tempOutputPath = _tempFileManager.CreateTempVideoPath(outputDirectory, extension);
        string passLogPrefix = _tempFileManager.CreatePassLogPrefix();

        // Stream copy (Remux) fast path
        if (preset.VideoCodec == VideoCodecChoice.Copy)
        {
            return new EncodingPlan
            {
                InputFilePath = source.FilePath,
                OutputFilePath = finalOutputPath,
                TempOutputFilePath = tempOutputPath,
                PassLogPrefix = passLogPrefix,
                Mode = preset.Mode,
                Container = preset.Container,
                VideoEncoder = "copy",
                AudioEncoder = preset.StripAudio || !source.HasAudio ? null : "copy",
                OutputWidth = source.DisplayWidth,
                OutputHeight = source.DisplayHeight,
                NeedsScaling = false,
                UseTwoPass = false,
                UseStreamCopy = true,
                StripAudio = preset.StripAudio || !source.HasAudio,
                ResolvedHardware = HardwarePreference.Cpu,
                AttemptNumber = attemptNumber,
                MaxAttempts = 1
            };
        }

        // Resolution calculation (never upscale, preserve aspect ratio, enforce even dimensions for yuv420p)
        var (outW, outH, needsScale) = ResolveOutputDimensions(
            source.DisplayWidth,
            source.DisplayHeight,
            preset.MaxWidth,
            preset.MaxHeight);

        double sourceFps = source.FrameRate > 0 ? source.FrameRate : 30.0;
        double effectiveFps = preset.TargetFps.HasValue
            ? Math.Min(sourceFps, preset.TargetFps.Value)
            : sourceFps;

        // Hardware & encoder selection
        HardwarePreference requestedHw = forceCpuFallback
            ? HardwarePreference.Cpu
            : (preset.HardwarePreference == HardwarePreference.Auto ? settings.DefaultHardwarePreference : preset.HardwarePreference);

        var (videoEncoder, resolvedHw, fallbackNotice) = ResolveVideoEncoder(
            preset.VideoCodec,
            requestedHw,
            preset.Mode,
            environment.Encoders);

        bool isCpuEncoder = resolvedHw == HardwarePreference.Cpu;
        bool useTwoPass = preset.Mode == CompressionMode.TargetFileSize && preset.PreferTwoPass && isCpuEncoder && videoEncoder is "libx264" or "libx265";

        var warnings = new List<string>();
        var recommendations = new List<string>();
        if (!string.IsNullOrWhiteSpace(fallbackNotice))
        {
            warnings.Add(fallbackNotice);
        }

        if (preset.Mode == CompressionMode.TargetFileSize && !isCpuEncoder)
        {
            warnings.Add($"Đang dùng bộ mã hóa phần cứng ({videoEncoder}) trong chế độ dung lượng mục tiêu. CPU Two-Pass (libx264) thường kiểm soát dung lượng và độ nét chữ chính xác hơn.");
        }

        long? videoBitrateBps = null;
        long? maxRateBps = null;
        long? bufSizeBps = null;
        long audioBitrateBps = 0;
        int? crf = null;
        FeasibilityLevel feasibility = FeasibilityLevel.Optimal;

        bool stripAudio = preset.StripAudio || !source.HasAudio || preset.AudioCodec == AudioCodecChoice.None;
        string? audioEncoder = ResolveAudioEncoder(preset.AudioCodec, preset.Container, stripAudio);

        if (preset.Mode == CompressionMode.TargetFileSize)
        {
            long hardLimit = preset.HardLimitBytes ?? 20_000_000L;
            long targetBytes = preset.TargetBytes ?? (long)(hardLimit * 0.95);

            var budget = TargetSizeCalculator.Calculate(
                source,
                targetBytes,
                hardLimit,
                stripAudio,
                preset.AudioBitrateKbps,
                outW,
                outH,
                effectiveFps,
                preset.OptimizeForScreenText);

            videoBitrateBps = overrideVideoBitrateBps ?? budget.VideoBitrateBps;
            audioBitrateBps = budget.AudioBitrateBps;
            feasibility = budget.Feasibility;
            warnings.AddRange(budget.Warnings);
            recommendations.AddRange(budget.Recommendations);

            // Constrain spikes for VBR/GPU encoders
            maxRateBps = (long)(videoBitrateBps.Value * 1.25);
            bufSizeBps = videoBitrateBps.Value * 2;
        }
        else if (preset.Mode == CompressionMode.ConstantQuality)
        {
            crf = preset.Crf ?? (preset.VideoCodec == VideoCodecChoice.H265 ? 26 : 22);
            audioBitrateBps = stripAudio ? 0 : preset.AudioBitrateKbps * 1000L;
        }
        else // CustomSettings
        {
            if (preset.CustomVideoBitrateKbps is > 0)
            {
                videoBitrateBps = preset.CustomVideoBitrateKbps.Value * 1000L;
                maxRateBps = (long)(videoBitrateBps.Value * 1.3);
                bufSizeBps = videoBitrateBps.Value * 2;
            }
            else
            {
                crf = preset.Crf ?? 23;
            }
            audioBitrateBps = stripAudio ? 0 : preset.AudioBitrateKbps * 1000L;
        }

        return new EncodingPlan
        {
            InputFilePath = source.FilePath,
            OutputFilePath = finalOutputPath,
            TempOutputFilePath = tempOutputPath,
            PassLogPrefix = passLogPrefix,
            Mode = preset.Mode,
            Container = preset.Container,
            VideoEncoder = videoEncoder,
            AudioEncoder = audioEncoder,
            VideoBitrateBps = videoBitrateBps,
            MaxRateBps = maxRateBps,
            BufSizeBps = bufSizeBps,
            AudioBitrateBps = audioBitrateBps,
            Crf = crf,
            EncoderPreset = string.IsNullOrWhiteSpace(preset.EncoderPreset) ? "medium" : preset.EncoderPreset,
            PixelFormat = string.IsNullOrWhiteSpace(preset.PixelFormat) ? "yuv420p" : preset.PixelFormat,
            TargetFps = preset.TargetFps.HasValue ? effectiveFps : null,
            OutputWidth = outW,
            OutputHeight = outH,
            NeedsScaling = needsScale,
            UseTwoPass = useTwoPass,
            UseStreamCopy = false,
            StripAudio = stripAudio,
            OptimizeForScreenText = preset.OptimizeForScreenText,
            HardLimitBytes = preset.Mode == CompressionMode.TargetFileSize ? (preset.HardLimitBytes ?? 20_000_000L) : null,
            TargetBytes = preset.Mode == CompressionMode.TargetFileSize ? (preset.TargetBytes ?? 19_000_000L) : null,
            ResolvedHardware = resolvedHw,
            FallbackNotice = fallbackNotice,
            Feasibility = feasibility,
            Warnings = warnings,
            Recommendations = recommendations,
            AttemptNumber = attemptNumber,
            MaxAttempts = Math.Clamp(settings.MaxRetries, 1, 5)
        };
    }

    public static (int Width, int Height, bool NeedsScaling) ResolveOutputDimensions(
        int sourceWidth,
        int sourceHeight,
        int? maxWidth,
        int? maxHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            return (1920, 1080, false);
        }

        double scale = 1.0;
        if (maxWidth is > 0 && sourceWidth > maxWidth.Value)
        {
            scale = Math.Min(scale, (double)maxWidth.Value / sourceWidth);
        }
        if (maxHeight is > 0 && sourceHeight > maxHeight.Value)
        {
            scale = Math.Min(scale, (double)maxHeight.Value / sourceHeight);
        }

        // Never upscale!
        scale = Math.Min(scale, 1.0);

        int targetW = MakeEven((int)Math.Round(sourceWidth * scale));
        int targetH = MakeEven((int)Math.Round(sourceHeight * scale));
        bool needsScaling = targetW != sourceWidth || targetH != sourceHeight;

        return (targetW, targetH, needsScaling);
    }

    private static int MakeEven(int value) => Math.Max(2, value - (value % 2));

    private static (string EncoderName, HardwarePreference ResolvedHw, string? FallbackNotice) ResolveVideoEncoder(
        VideoCodecChoice codec,
        HardwarePreference preference,
        CompressionMode mode,
        IReadOnlyList<EncoderCapability> capabilities)
    {
        string cpuFallback = codec switch
        {
            VideoCodecChoice.H264 => "libx264",
            VideoCodecChoice.H265 => "libx265",
            VideoCodecChoice.Av1 => "libsvtav1",
            _ => "libx264"
        };

        // In Auto mode for Target File Size, prefer CPU software encoding (2-pass accuracy + text clarity)
        if (preference == HardwarePreference.Auto && mode == CompressionMode.TargetFileSize)
        {
            return (cpuFallback, HardwarePreference.Cpu, null);
        }

        if (preference == HardwarePreference.Cpu)
        {
            return (cpuFallback, HardwarePreference.Cpu, null);
        }

        if (preference == HardwarePreference.Auto)
        {
            // For ConstantQuality / Fast modes in Auto, pick verified hardware encoder if available (NVENC -> QSV -> AMF -> CPU)
            HardwarePreference[] order = [HardwarePreference.Nvidia, HardwarePreference.Intel, HardwarePreference.Amd];
            foreach (var hw in order)
            {
                var match = capabilities.FirstOrDefault(c => c.Codec == codec && c.Hardware == hw && c.IsAvailable);
                if (match is not null)
                {
                    return (match.EncoderName, hw, null);
                }
            }
            return (cpuFallback, HardwarePreference.Cpu, null);
        }

        var explicitMatch = capabilities.FirstOrDefault(c => c.Codec == codec && c.Hardware == preference && c.IsAvailable);
        if (explicitMatch is not null)
        {
            return (explicitMatch.EncoderName, preference, null);
        }

        return (cpuFallback, HardwarePreference.Cpu, $"Bộ mã hóa phần cứng {preference} cho {codec} không khả dụng trên máy này. Đã tự động chuyển sang CPU ({cpuFallback}).");
    }

    private static string? ResolveAudioEncoder(AudioCodecChoice choice, OutputContainer container, bool stripAudio)
    {
        if (stripAudio || choice == AudioCodecChoice.None) return null;
        if (choice == AudioCodecChoice.Copy) return "copy";
        if (container == OutputContainer.WebM) return "libopus";

        return choice switch
        {
            AudioCodecChoice.Aac => "aac",
            AudioCodecChoice.Opus => "libopus",
            _ => "aac"
        };
    }
}
