using FrameForge.Domain.Enums;

namespace FrameForge.Domain.Entities;

public sealed record EncodingPlan
{
    public required string InputFilePath { get; init; }
    public required string OutputFilePath { get; init; }
    public required string TempOutputFilePath { get; init; }
    public required string PassLogPrefix { get; init; }
    public CompressionMode Mode { get; init; }
    public OutputContainer Container { get; init; }
    public required string VideoEncoder { get; init; }
    public string? AudioEncoder { get; init; }
    public long? VideoBitrateBps { get; init; }
    public long? MaxRateBps { get; init; }
    public long? BufSizeBps { get; init; }
    public long AudioBitrateBps { get; init; }
    public int? Crf { get; init; }
    public string EncoderPreset { get; init; } = "medium";
    public string PixelFormat { get; init; } = "yuv420p";
    public double? TargetFps { get; init; }
    public int OutputWidth { get; init; }
    public int OutputHeight { get; init; }
    public bool NeedsScaling { get; init; }
    public bool UseTwoPass { get; init; }
    public bool UseStreamCopy { get; init; }
    public bool StripAudio { get; init; }
    public bool OptimizeForScreenText { get; init; }
    public long? HardLimitBytes { get; init; }
    public long? TargetBytes { get; init; }
    public HardwarePreference ResolvedHardware { get; init; }
    public string? FallbackNotice { get; init; }
    public FeasibilityLevel Feasibility { get; init; } = FeasibilityLevel.Optimal;
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Recommendations { get; init; } = [];
    public int AttemptNumber { get; init; } = 1;
    public int MaxAttempts { get; init; } = 3;
    public TimeSpan? SourceStart { get; init; }
    public TimeSpan? SourceDuration { get; init; }
}

public sealed record EncodingProgress
{
    public double Percentage { get; init; }
    public int PassNumber { get; init; } = 1;
    public int TotalPasses { get; init; } = 1;
    public TimeSpan Elapsed { get; init; }
    public TimeSpan? EstimatedRemaining { get; init; }
    public double Speed { get; init; }
    public double EncodingFps { get; init; }
    public long CurrentOutputBytes { get; init; }
    public string EncoderName { get; init; } = string.Empty;
    public JobStatus Stage { get; init; } = JobStatus.Compressing;
}

public sealed record ValidationResult
{
    public bool IsValid { get; init; }
    public long ActualFileSizeBytes { get; init; }
    public TimeSpan ActualDuration { get; init; }
    public int ActualWidth { get; init; }
    public int ActualHeight { get; init; }
    public double ActualFps { get; init; }
    public bool ExceedsSizeLimit { get; init; }
    public string? FailureReason { get; init; }
}
