using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Planning;

public sealed record CompatibilityResult(bool IsCompatible, bool CanStreamCopy, string? Message = null);

public static class CompatibilityChecker
{
    public static string GetFileExtension(OutputContainer container) => container switch
    {
        OutputContainer.Mp4 => ".mp4",
        OutputContainer.Mkv => ".mkv",
        OutputContainer.WebM => ".webm",
        OutputContainer.Mov => ".mov",
        _ => ".mp4"
    };

    public static CompatibilityResult Check(
        OutputContainer container,
        VideoCodecChoice videoCodec,
        AudioCodecChoice audioCodec,
        MediaInfo? sourceInfo = null)
    {
        if (container == OutputContainer.WebM)
        {
            if (videoCodec is VideoCodecChoice.H264 or VideoCodecChoice.H265)
            {
                return new CompatibilityResult(false, false, "Container WebM chỉ hỗ trợ VP8, VP9 hoặc AV1 (không hỗ trợ H.264/H.265).");
            }
            if (audioCodec == AudioCodecChoice.Aac)
            {
                return new CompatibilityResult(false, false, "Container WebM không hỗ trợ âm thanh AAC; hãy chọn Opus hoặc bỏ âm thanh.");
            }
        }

        if (container == OutputContainer.Mov && videoCodec == VideoCodecChoice.Av1)
        {
            return new CompatibilityResult(false, false, "Container MOV có độ tương thích kém với AV1; hãy dùng MP4 hoặc MKV.");
        }

        bool canStreamCopy = false;
        if (sourceInfo is not null)
        {
            bool videoCompatibleForCopy = IsSourceVideoCompatibleWithContainer(sourceInfo.VideoCodec, container);
            bool audioCompatibleForCopy = !sourceInfo.HasAudio || IsSourceAudioCompatibleWithContainer(sourceInfo.AudioCodec, container);
            canStreamCopy = videoCompatibleForCopy && audioCompatibleForCopy;

            if (videoCodec == VideoCodecChoice.Copy && !videoCompatibleForCopy)
            {
                return new CompatibilityResult(false, false, $"Codec nguồn '{sourceInfo.VideoCodec}' không tương thích Stream Copy vào container {container}.");
            }
            if (audioCodec == AudioCodecChoice.Copy && sourceInfo.HasAudio && !audioCompatibleForCopy)
            {
                return new CompatibilityResult(false, false, $"Audio nguồn '{sourceInfo.AudioCodec}' không tương thích Stream Copy vào container {container}.");
            }
        }

        return new CompatibilityResult(true, canStreamCopy);
    }

    public static bool IsSourceVideoCompatibleWithContainer(string? sourceCodec, OutputContainer container)
    {
        if (string.IsNullOrWhiteSpace(sourceCodec)) return false;
        string c = sourceCodec.Trim().ToLowerInvariant();
        return container switch
        {
            OutputContainer.Mp4 => c is "h264" or "hevc" or "h265" or "av1" or "mpeg4",
            OutputContainer.Mov => c is "h264" or "hevc" or "h265" or "prores" or "mpeg4",
            OutputContainer.Mkv => true,
            OutputContainer.WebM => c is "vp8" or "vp9" or "av1",
            _ => false
        };
    }

    public static bool IsSourceAudioCompatibleWithContainer(string? sourceAudioCodec, OutputContainer container)
    {
        if (string.IsNullOrWhiteSpace(sourceAudioCodec)) return true;
        string c = sourceAudioCodec.Trim().ToLowerInvariant();
        return container switch
        {
            OutputContainer.Mp4 => c is "aac" or "mp3" or "ac3" or "eac3" or "opus" or "alac",
            OutputContainer.Mov => c is "aac" or "mp3" or "pcm_s16le" or "pcm_s24le" or "alac",
            OutputContainer.Mkv => true,
            OutputContainer.WebM => c is "opus" or "vorbis",
            _ => false
        };
    }
}
