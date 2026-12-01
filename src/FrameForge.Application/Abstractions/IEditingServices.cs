using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Abstractions;

public interface IEditingProbeService
{
    Task<DetailedMediaInfo> ProbeDetailedAsync(string filePath, string ffprobePath, CancellationToken cancellationToken = default);
    Task<KeyframeIndex> ProbeKeyframesAsync(string filePath, int videoStreamIndex, string ffprobePath, CancellationToken cancellationToken = default);
}

public interface ISegmentValidationService
{
    Task<ValidationResult> ValidateSegmentAsync(
        string outputPath,
        TimeSpan expectedDuration,
        double sourceAspectRatio,
        string ffprobePath,
        string? ffmpegPath,
        long? hardLimitBytes,
        bool strictDecodeCheck = false,
        bool exactTolerance = false,
        CancellationToken cancellationToken = default);
}

public interface IDetectionService
{
    Task<IReadOnlyList<DetectionInterval>> DetectAsync(
        string filePath,
        DetectionKind kind,
        TimeSpan totalDuration,
        double threshold,
        double minDurationSeconds,
        int? streamIndex,
        string ffmpegPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
