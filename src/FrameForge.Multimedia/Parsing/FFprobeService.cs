using System.Globalization;
using System.Text.Json;
using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;

namespace FrameForge.Multimedia.Parsing;

public sealed class FFprobeService : IFFprobeService
{
    private readonly IProcessRunner _processRunner;

    public FFprobeService(IProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<MediaInfo> ProbeAsync(string filePath, string ffprobePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Không tìm thấy tệp video nguồn.", filePath);
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length == 0)
        {
            throw new InvalidDataException("Tệp video rỗng (0 bytes) hoặc bị hỏng.");
        }

        IReadOnlyList<string> args =
        [
            "-v", "error",
            "-print_format", "json",
            "-show_format",
            "-show_streams",
            filePath
        ];

        var result = await _processRunner.RunAsync(ffprobePath, args, cancellationToken, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        if (result.WasCancelled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Phân tích video đã bị hủy.", cancellationToken);
        }
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            string errDetail = string.IsNullOrWhiteSpace(result.StandardError) ? "Không đọc được thông tin media." : result.StandardError.Trim();
            throw new InvalidDataException($"Tệp không hợp lệ hoặc không phải video hỗ trợ: {errDetail}");
        }

        using var doc = JsonDocument.Parse(result.StandardOutput);
        var root = doc.RootElement;

        if (!root.TryGetProperty("streams", out var streamsEl) || streamsEl.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Không tìm thấy luồng dữ liệu nào trong tệp.");
        }

        JsonElement? videoStream = null;
        JsonElement? audioStream = null;

        foreach (var stream in streamsEl.EnumerateArray())
        {
            string? codecType = GetString(stream, "codec_type");
            if (codecType == "video" && videoStream is null)
            {
                // Skip attached cover art / MJPEG thumbnail streams if another real video stream exists
                bool isAttachedPic = stream.TryGetProperty("disposition", out var disp)
                    && disp.TryGetProperty("attached_pic", out var ap)
                    && ap.ValueKind == JsonValueKind.Number
                    && ap.GetInt32() == 1;
                if (!isAttachedPic)
                {
                    videoStream = stream;
                }
            }
            else if (codecType == "audio" && audioStream is null)
            {
                audioStream = stream;
            }
        }

        if (videoStream is null)
        {
            throw new InvalidDataException("Tệp không chứa luồng video hợp lệ.");
        }

        var vs = videoStream.Value;
        int width = GetInt(vs, "width");
        int height = GetInt(vs, "height");
        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException("Không xác định được độ phân giải video hợp lệ.");
        }

        double formatDuration = root.TryGetProperty("format", out var formatEl) ? GetDouble(formatEl, "duration") : 0;
        double streamDuration = GetDouble(vs, "duration");
        double durationSec = formatDuration > 0 ? formatDuration : streamDuration;

        long formatBitrate = root.TryGetProperty("format", out formatEl) ? GetLong(formatEl, "bit_rate") : 0;
        long streamBitrate = GetLong(vs, "bit_rate");
        long effectiveBitrate = formatBitrate > 0 ? formatBitrate : streamBitrate;
        if (effectiveBitrate <= 0 && durationSec > 0)
        {
            effectiveBitrate = (long)((fileInfo.Length * 8.0) / durationSec);
        }

        double avgFps = ParseFraction(GetString(vs, "avg_frame_rate"));
        double rFps = ParseFraction(GetString(vs, "r_frame_rate"));
        double effectiveFps = avgFps > 0.1 ? avgFps : (rFps > 0.1 ? rFps : 30.0);
        bool isVfr = avgFps > 0.1 && rFps > 0.1 && Math.Abs(rFps - avgFps) / Math.Max(avgFps, 1.0) > 0.05;

        int rotation = ParseRotation(vs);

        bool hasAudio = audioStream.HasValue;
        string? audioCodec = hasAudio ? GetString(audioStream!.Value, "codec_name") : null;
        long audioBitrate = hasAudio ? GetLong(audioStream!.Value, "bit_rate") : 0;
        int audioChannels = hasAudio ? GetInt(audioStream!.Value, "channels") : 0;
        int audioSampleRate = hasAudio ? GetInt(audioStream!.Value, "sample_rate") : 0;

        string containerFormat = root.TryGetProperty("format", out formatEl)
            ? GetString(formatEl, "format_name") ?? Path.GetExtension(filePath).TrimStart('.')
            : Path.GetExtension(filePath).TrimStart('.');

        return new MediaInfo
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileSizeBytes = fileInfo.Length,
            Duration = TimeSpan.FromSeconds(Math.Max(0, durationSec)),
            Width = width,
            Height = height,
            RotationDegrees = rotation,
            FrameRate = Math.Round(effectiveFps, 2),
            IsVariableFrameRate = isVfr,
            VideoCodec = GetString(vs, "codec_name") ?? "unknown",
            PixelFormat = GetString(vs, "pix_fmt") ?? "unknown",
            BitrateBps = effectiveBitrate,
            HasAudio = hasAudio,
            AudioCodec = audioCodec,
            AudioBitrateBps = audioBitrate,
            AudioChannels = audioChannels,
            AudioSampleRate = audioSampleRate,
            ContainerFormat = containerFormat
        };
    }

    public static double ParseFraction(string? fraction)
    {
        if (string.IsNullOrWhiteSpace(fraction)) return 0;
        string[] parts = fraction.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], CultureInfo.InvariantCulture, out double num)
            && double.TryParse(parts[1], CultureInfo.InvariantCulture, out double den)
            && den > 0)
        {
            return num / den;
        }
        return double.TryParse(fraction, CultureInfo.InvariantCulture, out double val) ? val : 0;
    }

    private static int ParseRotation(JsonElement stream)
    {
        if (stream.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
        {
            string? rotStr = GetString(tags, "rotate");
            if (int.TryParse(rotStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r))
                return ((r % 360) + 360) % 360;
        }

        if (stream.TryGetProperty("side_data_list", out var sideData) && sideData.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in sideData.EnumerateArray())
            {
                if (item.TryGetProperty("rotation", out var rotEl))
                {
                    int rot = rotEl.ValueKind switch
                    {
                        JsonValueKind.Number => (int)Math.Round(rotEl.GetDouble()),
                        JsonValueKind.String when double.TryParse(rotEl.GetString(), CultureInfo.InvariantCulture, out double d) => (int)Math.Round(d),
                        _ => 0
                    };
                    if (rot != 0)
                        return ((rot % 360) + 360) % 360;
                }
            }
        }

        return 0;
    }

    private static string? GetString(JsonElement el, string prop)
    {
        return el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static int GetInt(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), CultureInfo.InvariantCulture, out int s)) return s;
        return 0;
    }

    private static long GetLong(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n)) return n;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), CultureInfo.InvariantCulture, out long s)) return s;
        return 0;
    }

    private static double GetDouble(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), CultureInfo.InvariantCulture, out double s)) return s;
        return 0;
    }
}
