namespace FrameForge.Domain.Entities;

public sealed record MediaInfo
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public long FileSizeBytes { get; init; }
    public TimeSpan Duration { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int RotationDegrees { get; init; }
    public double FrameRate { get; init; }
    public bool IsVariableFrameRate { get; init; }
    public string VideoCodec { get; init; } = string.Empty;
    public string PixelFormat { get; init; } = string.Empty;
    public long BitrateBps { get; init; }
    public bool HasAudio { get; init; }
    public string? AudioCodec { get; init; }
    public long AudioBitrateBps { get; init; }
    public int AudioChannels { get; init; }
    public int AudioSampleRate { get; init; }
    public string ContainerFormat { get; init; } = string.Empty;
    public string? ThumbnailPath { get; init; }

    public int DisplayWidth => Math.Abs(RotationDegrees % 180) == 90 ? Height : Width;
    public int DisplayHeight => Math.Abs(RotationDegrees % 180) == 90 ? Width : Height;
    public bool IsPortrait => DisplayHeight > DisplayWidth;
    public double AspectRatio => DisplayHeight > 0 ? (double)DisplayWidth / DisplayHeight : 16.0 / 9.0;
    public string ResolutionLabel => $"{DisplayWidth}×{DisplayHeight}";
}
