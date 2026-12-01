using FrameForge.Domain.Enums;

namespace FrameForge.Domain.Entities;

public sealed record EncoderCapability
{
    public required string EncoderName { get; init; }
    public required VideoCodecChoice Codec { get; init; }
    public required HardwarePreference Hardware { get; init; }
    public bool IsAvailable { get; init; }
    public string DiagnosticMessage { get; init; } = string.Empty;
}

public sealed record FFmpegEnvironmentStatus
{
    public bool IsReady { get; init; }
    public string? FFmpegPath { get; init; }
    public string? FFprobePath { get; init; }
    public string? Version { get; init; }
    public IReadOnlyList<EncoderCapability> Encoders { get; init; } = [];
    public string? ErrorMessage { get; init; }
}

public sealed record HistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string InputFileName { get; init; }
    public required string InputFilePath { get; init; }
    public string? OutputFilePath { get; init; }
    public IReadOnlyList<string>? OutputFilePaths { get; init; }
    public string? ManifestFilePath { get; init; }
    public long OriginalSizeBytes { get; init; }
    public long OutputSizeBytes { get; init; }
    public double ReductionPercent => OriginalSizeBytes > 0
        ? Math.Round((1.0 - (double)OutputSizeBytes / OriginalSizeBytes) * 100.0, 1)
        : 0;
    public double ProcessingDurationSeconds { get; init; }
    public string PresetName { get; init; } = string.Empty;
    public string EncoderUsed { get; init; } = string.Empty;
    public string OutputResolution { get; init; } = string.Empty;
    public double OutputFps { get; init; }
    public DateTimeOffset CompletedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public JobStatus Status { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed record AppSettings
{
    public ThemePreference Theme { get; init; } = ThemePreference.System;
    public LanguagePreference Language { get; init; } = LanguagePreference.Vietnamese;
    public string? CustomFFmpegDirectory { get; init; }
    public HardwarePreference DefaultHardwarePreference { get; init; } = HardwarePreference.Auto;
    public string DefaultPresetId { get; init; } = "antigravity-under-20mb";
    public bool UseSourceDirectoryForOutput { get; init; } = true;
    public string? CustomOutputDirectory { get; init; }
    public ConflictPolicy ConflictPolicy { get; init; } = ConflictPolicy.AutoRename;
    public int MaxParallelJobs { get; init; } = 1;
    public int MaxRetries { get; init; } = 3;
}
