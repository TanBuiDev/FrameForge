using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Planning;

public sealed record BitrateBudgetResult
{
    public long TargetBytes { get; init; }
    public long HardLimitBytes { get; init; }
    public long ContainerOverheadBytes { get; init; }
    public long VideoBitrateBps { get; init; }
    public long AudioBitrateBps { get; init; }
    public double BitsPerPixelFrame { get; init; }
    public FeasibilityLevel Feasibility { get; init; }
    public bool IsSourceAlreadyUnderLimit { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Recommendations { get; init; } = [];
}

public static class TargetSizeCalculator
{
    public const long MinimumViableVideoBitrateBps = 80_000; // 80 kbps absolute floor
    public const double ContainerOverheadRatio = 0.025;      // 2.5% conservative MP4/MKV muxing overhead
    public const long MinimumContainerOverheadBytes = 65_536; // 64 KB fixed header/moov floor

    public static BitrateBudgetResult Calculate(
        MediaInfo source,
        long targetBytes,
        long hardLimitBytes,
        bool stripAudio,
        int audioBitrateKbps,
        int outputWidth,
        int outputHeight,
        double outputFps,
        bool optimizeForScreenText = false)
    {
        ArgumentNullException.ThrowIfNull(source);

        var warnings = new List<string>();
        var recommendations = new List<string>();

        double durationSeconds = Math.Max(source.Duration.TotalSeconds, 0.5);
        long safeTargetBytes = Math.Min(targetBytes, (long)(hardLimitBytes * 0.98));
        long overheadBytes = Math.Max(MinimumContainerOverheadBytes, (long)Math.Ceiling(safeTargetBytes * ContainerOverheadRatio));
        long usableBytes = Math.Max(0, safeTargetBytes - overheadBytes);
        double totalBitsPerSecond = (usableBytes * 8.0) / durationSeconds;

        long audioBps = (!stripAudio && source.HasAudio) ? Math.Max(32, audioBitrateKbps) * 1000L : 0L;
        long videoBps = (long)Math.Floor(totalBitsPerSecond - audioBps);

        bool alreadyUnderLimit = source.FileSizeBytes > 0 && source.FileSizeBytes < hardLimitBytes;
        if (alreadyUnderLimit)
        {
            warnings.Add($"Video nguồn ({FormatMegabytes(source.FileSizeBytes)} MB) đã nhỏ hơn giới hạn mục tiêu ({FormatMegabytes(hardLimitBytes)} MB).");
        }

        double pixelsPerSecond = Math.Max(1.0, (double)outputWidth * outputHeight * Math.Max(1.0, outputFps));
        double bppf = videoBps > 0 ? videoBps / pixelsPerSecond : 0.0;

        // Screen recordings have high temporal redundancy (static UI) and remain readable at lower BPPF than live-action camera footage.
        double optimalThreshold = optimizeForScreenText ? 0.032 : 0.065;
        double acceptableThreshold = optimizeForScreenText ? 0.016 : 0.035;
        double warningThreshold = optimizeForScreenText ? 0.008 : 0.018;

        FeasibilityLevel feasibility;
        if (videoBps < MinimumViableVideoBitrateBps || bppf < warningThreshold)
        {
            feasibility = FeasibilityLevel.Infeasible;
            warnings.Add("Mục tiêu dung lượng quá thấp so với thời lượng và độ phân giải hiện tại; chất lượng hình ảnh/chữ sẽ rất kém hoặc không đạt giới hạn.");
            BuildAlternativeRecommendations(recommendations, outputWidth, outputHeight, outputFps, stripAudio, source.HasAudio);
        }
        else if (bppf < acceptableThreshold)
        {
            feasibility = FeasibilityLevel.Warning;
            warnings.Add("Bitrate video thấp — chữ nhỏ hoặc vùng chuyển động nhanh có thể giảm độ sắc nét.");
            BuildAlternativeRecommendations(recommendations, outputWidth, outputHeight, outputFps, stripAudio, source.HasAudio);
        }
        else if (bppf < optimalThreshold)
        {
            feasibility = FeasibilityLevel.Acceptable;
        }
        else
        {
            feasibility = FeasibilityLevel.Optimal;
        }

        long clampedVideoBps = Math.Max(MinimumViableVideoBitrateBps, videoBps);

        return new BitrateBudgetResult
        {
            TargetBytes = safeTargetBytes,
            HardLimitBytes = hardLimitBytes,
            ContainerOverheadBytes = overheadBytes,
            VideoBitrateBps = clampedVideoBps,
            AudioBitrateBps = audioBps,
            BitsPerPixelFrame = bppf,
            Feasibility = feasibility,
            IsSourceAlreadyUnderLimit = alreadyUnderLimit,
            Warnings = warnings,
            Recommendations = recommendations
        };
    }

    public static long CalculateRetryVideoBitrate(long previousVideoBitrateBps, long actualOutputBytes, long targetBytes)
    {
        if (actualOutputBytes <= 0 || previousVideoBitrateBps <= MinimumViableVideoBitrateBps)
        {
            return MinimumViableVideoBitrateBps;
        }

        double ratio = ((double)targetBytes / actualOutputBytes) * 0.95;
        ratio = Math.Clamp(ratio, 0.35, 0.92);
        return Math.Max(MinimumViableVideoBitrateBps, (long)Math.Floor(previousVideoBitrateBps * ratio));
    }

    private static void BuildAlternativeRecommendations(
        List<string> recommendations,
        int outputWidth,
        int outputHeight,
        double outputFps,
        bool stripAudio,
        bool hasAudio)
    {
        int maxDim = Math.Max(outputWidth, outputHeight);
        if (maxDim > 1280)
        {
            recommendations.Add("Giảm độ phân giải tối đa xuống 1080p hoặc 720p để tăng độ rõ nét trên mỗi pixel.");
        }
        if (outputFps > 15.5)
        {
            recommendations.Add("Giảm FPS xuống 15 FPS (rất phù hợp cho video quay màn hình).");
        }
        else if (outputFps > 10.5)
        {
            recommendations.Add("Có thể giảm xuống 10 FPS cho video quay màn hình dài.");
        }
        if (!stripAudio && hasAudio)
        {
            recommendations.Add("Loại bỏ âm thanh hoặc giảm audio bitrate xuống 64 kbps để dành thêm ngân sách cho hình ảnh.");
        }
        recommendations.Add("Hoặc tăng giới hạn dung lượng mục tiêu nếu nền tảng đích cho phép.");
    }

    private static string FormatMegabytes(long bytes) => (bytes / 1_000_000.0).ToString("F2");
}
