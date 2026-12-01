using FrameForge.Domain.Enums;

namespace FrameForge.Domain.Entities;

public sealed record StreamDetail
{
    public int Index { get; init; }
    public required string CodecType { get; init; }
    public string CodecName { get; init; } = string.Empty;
    public string CodecTagString { get; init; } = string.Empty;
    public string Profile { get; init; } = string.Empty;
    public string PixelFormat { get; init; } = string.Empty;
    public int Width { get; init; }
    public int Height { get; init; }
    public int HasBFrames { get; init; }
    public string TimeBase { get; init; } = string.Empty;
    public double? TimeBaseSeconds { get; init; }
    public long BitrateBps { get; init; }
    public int Channels { get; init; }
    public int SampleRate { get; init; }
    public string ChannelLayout { get; init; } = string.Empty;
    public string? Language { get; init; }
    public string? Title { get; init; }
    public string? HandlerName { get; init; }
    public bool IsAttachedPic { get; init; }
    public bool IsDefaultSelected { get; init; }
}

public sealed record MediaChapter
{
    public int Index { get; init; }
    public TimeSpan Start { get; init; }
    public TimeSpan End { get; init; }
    public string Title { get; init; } = string.Empty;
}

public sealed record KeyframeEntry
{
    public double PtsSeconds { get; init; }
    public long? ByteOffset { get; init; }
    public long? PacketSize { get; init; }
    public bool IsKeyframe { get; init; }
}

public sealed record KeyframeIndex
{
    public required string FilePath { get; init; }
    public long FileSizeBytes { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public int VideoStreamIndex { get; init; }
    public IReadOnlyList<KeyframeEntry> Keyframes { get; init; } = [];
    public IReadOnlyList<long> GopEstimatedBytes { get; init; } = [];
}

public sealed record DetailedMediaInfo
{
    public required MediaInfo BaseInfo { get; init; }
    public TimeSpan StartTime { get; init; }
    public IReadOnlyList<StreamDetail> Streams { get; init; } = [];
    public IReadOnlyList<MediaChapter> Chapters { get; init; } = [];
}

public sealed record SegmentRange
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public long StartTicks { get; init; }
    public long EndTicks { get; init; }
    public string Label { get; init; } = string.Empty;
    public bool Selected { get; init; } = true;
    public bool IsMarker { get; init; }

    public TimeSpan Start => TimeSpan.FromTicks(StartTicks);
    public TimeSpan End => TimeSpan.FromTicks(EndTicks);
    public TimeSpan Duration => TimeSpan.FromTicks(Math.Max(0, EndTicks - StartTicks));
    public double StartSeconds => Start.TotalSeconds;
    public double EndSeconds => End.TotalSeconds;
    public double DurationSeconds => Duration.TotalSeconds;
}

public sealed record SegmentPlan
{
    public int PartNumber { get; init; }
    public required SegmentRange RequestedRange { get; init; }
    public required SegmentRange PlannedRange { get; init; }
    public long? EstimatedBytes { get; init; }
    public SplitProcessingMode EffectiveMode { get; init; }
    public IReadOnlyList<int> SelectedStreamIndices { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record SplitRequest
{
    public required string SourcePath { get; init; }
    public SplitMethod Method { get; init; } = SplitMethod.ByFileSize;
    public SplitProcessingMode ProcessingMode { get; init; } = SplitProcessingMode.Smart;
    public IReadOnlyList<SegmentRange> ManualSegments { get; init; } = [];
    public int? RequestedCount { get; init; }
    public TimeSpan? RequestedDuration { get; init; }
    public long? MaxBytesPerPart { get; init; } = 20_000_000L;
    public CompressionPreset? CompressionPreset { get; init; }
    public string? OutputDirectory { get; init; }
    public string OutputSuffix { get; init; } = "_part";
    public OutputContainer Container { get; init; } = OutputContainer.Mp4;
    public IReadOnlyList<int>? SelectedStreamIndices { get; init; }
    public bool KeepAllCompatibleStreams { get; init; } = true;
    public OverflowPolicy OverflowPolicy { get; init; } = OverflowPolicy.ResplitOrReencodeSmart;
    public int MaxSegmentsLimit { get; init; } = 1000;
    public bool InvertSelection { get; init; }
}

public sealed record SegmentResult
{
    public int PartNumber { get; init; }
    public required string OutputPath { get; init; }
    public TimeSpan PlannedStart { get; init; }
    public TimeSpan PlannedEnd { get; init; }
    public TimeSpan? ActualStart { get; init; }
    public TimeSpan? ActualEnd { get; init; }
    public TimeSpan ActualDuration { get; init; }
    public long SizeBytes { get; init; }
    public string VideoCodec { get; init; } = string.Empty;
    public SplitProcessingMode ActualMode { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public JobStatus Status { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed record SplitJobResult
{
    public JobStatus FinalStatus { get; init; }
    public IReadOnlyList<SegmentResult> Outputs { get; init; } = [];
    public string? ManifestPath { get; init; }
    public long OriginalSizeBytes { get; init; }
    public TimeSpan ProcessingDuration { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record SplitManifest
{
    public required string SourcePath { get; init; }
    public long SourceSizeBytes { get; init; }
    public SplitMethod Method { get; init; }
    public SplitProcessingMode RequestedMode { get; init; }
    public long? HardCapBytes { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<SegmentResult> Parts { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record ConcatRequest
{
    public required IReadOnlyList<string> InputPaths { get; init; }
    public string? OutputDirectory { get; init; }
    public string OutputFileName { get; init; } = "merged_output";
    public OutputContainer Container { get; init; } = OutputContainer.Mp4;
    public bool NormalizeIfIncompatible { get; init; }
    public CompressionPreset? NormalizePreset { get; init; }
    public bool PreserveMetadata { get; init; } = true;
}

public sealed record ConcatPreflightResult
{
    public bool IsCompatibleForStreamCopy { get; init; }
    public IReadOnlyList<string> IncompatibilityReasons { get; init; } = [];
    public IReadOnlyList<DetailedMediaInfo> FileDetails { get; init; } = [];
    public TimeSpan TotalExpectedDuration { get; init; }
}

public sealed record ConcatJobResult
{
    public JobStatus FinalStatus { get; init; }
    public string? OutputFilePath { get; init; }
    public long OutputSizeBytes { get; init; }
    public TimeSpan ActualDuration { get; init; }
    public TimeSpan ProcessingDuration { get; init; }
    public bool UsedStreamCopy { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public enum DetectionKind
{
    SceneChanges,
    Silence,
    BlackFrames
}

public sealed record DetectionInterval
{
    public TimeSpan Start { get; init; }
    public TimeSpan End { get; init; }
    public string Label { get; init; } = string.Empty;
}
