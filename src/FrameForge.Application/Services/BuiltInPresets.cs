using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Services;

public static class BuiltInPresets
{
    public const string CompactUnder20MbId = "compact-under-20mb";

    public static IReadOnlyList<CompressionPreset> All { get; } =
    [
        new CompressionPreset
        {
            Id = CompactUnder20MbId,
            Name = "Compact Share — Under 20 MB",
            Description = "Tối ưu cho chia sẻ nhanh & tải lên web/chat (dưới 20.000.000 bytes): giữ rõ chữ, UI và mã nguồn, mặc định 15 FPS, bỏ âm thanh (có thể bật lại).",
            IsBuiltIn = true,
            Mode = CompressionMode.TargetFileSize,
            HardLimitBytes = 20_000_000L,
            TargetBytes = 19_000_000L,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H264,
            PixelFormat = "yuv420p",
            EncoderPreset = "medium",
            TargetFps = 15,
            MaxWidth = null,
            MaxHeight = null,
            StripAudio = true,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 64,
            HardwarePreference = HardwarePreference.Auto,
            PreferTwoPass = true,
            OptimizeForScreenText = true,
            OutputSuffix = "_compact"
        },
        new CompressionPreset
        {
            Id = "screen-recording-text-clarity",
            Name = "Screen Recording — Text Clarity",
            Description = "Ưu tiên độ sắc nét văn bản và giao diện phần mềm với chất lượng ổn định (CRF 20, 30 FPS).",
            IsBuiltIn = true,
            Mode = CompressionMode.ConstantQuality,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H264,
            PixelFormat = "yuv420p",
            EncoderPreset = "medium",
            Crf = 20,
            TargetFps = 30,
            StripAudio = false,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 96,
            HardwarePreference = HardwarePreference.Cpu,
            PreferTwoPass = false,
            OptimizeForScreenText = true,
            OutputSuffix = "_clarity"
        },
        new CompressionPreset
        {
            Id = "high-quality",
            Name = "High Quality",
            Description = "Chất lượng hình ảnh cao (CRF 18), giữ nguyên độ phân giải và FPS gốc.",
            IsBuiltIn = true,
            Mode = CompressionMode.ConstantQuality,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H264,
            PixelFormat = "yuv420p",
            EncoderPreset = "slow",
            Crf = 18,
            TargetFps = null,
            StripAudio = false,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 160,
            HardwarePreference = HardwarePreference.Cpu,
            PreferTwoPass = false,
            OptimizeForScreenText = false,
            OutputSuffix = "_hq"
        },
        new CompressionPreset
        {
            Id = "balanced",
            Name = "Balanced",
            Description = "Cân bằng giữa dung lượng, tốc độ nén và chất lượng hình ảnh (CRF 23).",
            IsBuiltIn = true,
            Mode = CompressionMode.ConstantQuality,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H264,
            PixelFormat = "yuv420p",
            EncoderPreset = "medium",
            Crf = 23,
            TargetFps = null,
            StripAudio = false,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 128,
            HardwarePreference = HardwarePreference.Auto,
            PreferTwoPass = false,
            OptimizeForScreenText = false,
            OutputSuffix = "_balanced"
        },
        new CompressionPreset
        {
            Id = "fast-compression",
            Name = "Fast Compression",
            Description = "Ưu tiên tốc độ nén nhanh, tận dụng tăng tốc phần cứng GPU khi khả dụng.",
            IsBuiltIn = true,
            Mode = CompressionMode.ConstantQuality,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H264,
            PixelFormat = "yuv420p",
            EncoderPreset = "veryfast",
            Crf = 24,
            TargetFps = null,
            StripAudio = false,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 96,
            HardwarePreference = HardwarePreference.Auto,
            PreferTwoPass = false,
            OptimizeForScreenText = false,
            OutputSuffix = "_fast"
        },
        new CompressionPreset
        {
            Id = "maximum-compression",
            Name = "Maximum Compression",
            Description = "Tối ưu dung lượng nhỏ nhất bằng H.265 (HEVC), phù hợp lưu trữ.",
            IsBuiltIn = true,
            Mode = CompressionMode.ConstantQuality,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H265,
            PixelFormat = "yuv420p",
            EncoderPreset = "slow",
            Crf = 28,
            TargetFps = null,
            StripAudio = false,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 96,
            HardwarePreference = HardwarePreference.Cpu,
            PreferTwoPass = false,
            OptimizeForScreenText = false,
            OutputSuffix = "_maxcomp"
        },
        new CompressionPreset
        {
            Id = "custom",
            Name = "Custom",
            Description = "Tự do tùy chỉnh toàn bộ thông số encoder, bitrate, độ phân giải, FPS và âm thanh.",
            IsBuiltIn = true,
            Mode = CompressionMode.CustomSettings,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.H264,
            PixelFormat = "yuv420p",
            EncoderPreset = "medium",
            Crf = 23,
            TargetFps = null,
            StripAudio = false,
            AudioCodec = AudioCodecChoice.Aac,
            AudioBitrateKbps = 128,
            HardwarePreference = HardwarePreference.Auto,
            PreferTwoPass = false,
            OptimizeForScreenText = false,
            OutputSuffix = "_custom"
        }
    ];
}
