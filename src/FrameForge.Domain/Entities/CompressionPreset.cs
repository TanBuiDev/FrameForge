using FrameForge.Domain.Enums;

namespace FrameForge.Domain.Entities;

public sealed record CompressionPreset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public bool IsBuiltIn { get; init; }
    public CompressionMode Mode { get; init; } = CompressionMode.TargetFileSize;
    public long? HardLimitBytes { get; init; }
    public long? TargetBytes { get; init; }
    public OutputContainer Container { get; init; } = OutputContainer.Mp4;
    public VideoCodecChoice VideoCodec { get; init; } = VideoCodecChoice.H264;
    public string PixelFormat { get; init; } = "yuv420p";
    public string EncoderPreset { get; init; } = "medium";
    public int? Crf { get; init; }
    public int? CustomVideoBitrateKbps { get; init; }
    public double? TargetFps { get; init; }
    public int? MaxWidth { get; init; }
    public int? MaxHeight { get; init; }
    public bool StripAudio { get; init; }
    public AudioCodecChoice AudioCodec { get; init; } = AudioCodecChoice.Aac;
    public int AudioBitrateKbps { get; init; } = 96;
    public HardwarePreference HardwarePreference { get; init; } = HardwarePreference.Auto;
    public bool PreferTwoPass { get; init; } = true;
    public bool OptimizeForScreenText { get; init; }
    public string OutputSuffix { get; init; } = "_compressed";

    public override string ToString() => Name;
}
