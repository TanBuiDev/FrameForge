namespace FrameForge.Domain.Enums;

public enum JobStatus
{
    Pending,
    Analyzing,
    Compressing,
    Validating,
    Retrying,
    Completed,
    Failed,
    Cancelled
}

public enum JobType
{
    Compress,
    Convert,
    Split,
    Concat
}

public enum SplitMethod
{
    Manual,
    ByFileSize,
    ByDuration,
    ByCount,
    ByChapters,
    BySceneChanges,
    BySilence,
    ByBlackFrames,
    ByKeyframes
}

public enum SplitProcessingMode
{
    Lossless,
    Smart,
    CompressAndSplit,
    ExactReencode,
    HybridSmartCutExperimental
}

public enum OverflowPolicy
{
    FailIfExceeds,
    ResplitAtKeyframes,
    ResplitOrReencodeSmart
}

public enum CompressionMode
{
    TargetFileSize,
    ConstantQuality,
    CustomSettings
}

public enum HardwarePreference
{
    Auto,
    Cpu,
    Nvidia,
    Intel,
    Amd
}

public enum OutputContainer
{
    Mp4,
    Mkv,
    WebM,
    Mov
}

public enum VideoCodecChoice
{
    H264,
    H265,
    Av1,
    Copy
}

public enum AudioCodecChoice
{
    Aac,
    Opus,
    Copy,
    None
}

public enum ConflictPolicy
{
    AutoRename,
    AskUser
}

public enum ThemePreference
{
    System,
    Light,
    Dark
}

public enum LanguagePreference
{
    Vietnamese,
    English
}

public enum FeasibilityLevel
{
    Optimal,
    Acceptable,
    Warning,
    Infeasible
}
