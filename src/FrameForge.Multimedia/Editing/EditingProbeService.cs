using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;

namespace FrameForge.Multimedia.Editing;

public sealed class EditingProbeService : IEditingProbeService
{
    private readonly IProcessRunner _processRunner;
    private readonly IFFprobeService _baseProbeService;
    private readonly ConcurrentDictionary<string, KeyframeIndex> _keyframeCache = new(StringComparer.OrdinalIgnoreCase);

    public EditingProbeService(IProcessRunner processRunner, IFFprobeService baseProbeService)
    {
        _processRunner = processRunner;
        _baseProbeService = baseProbeService;
    }

    public async Task<DetailedMediaInfo> ProbeDetailedAsync(string filePath, string ffprobePath, CancellationToken cancellationToken = default)
    {
        var baseInfo = await _baseProbeService.ProbeAsync(filePath, ffprobePath, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<string> args =
        [
            "-v", "error",
            "-print_format", "json",
            "-show_format",
            "-show_streams",
            "-show_chapters",
            filePath
        ];

        var res = await _processRunner.RunAsync(ffprobePath, args, cancellationToken, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        if (res.WasCancelled || cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException("Phân tích chi tiết video đã bị hủy.", cancellationToken);

        if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.StandardOutput))
            throw new InvalidDataException($"Không thể đọc thông tin chi tiết từ FFprobe: {res.StandardError}");

        using var doc = JsonDocument.Parse(res.StandardOutput);
        var root = doc.RootElement;

        double startTimeSec = 0;
        if (root.TryGetProperty("format", out var formatEl))
        {
            startTimeSec = GetDouble(formatEl, "start_time");
        }

        var streams = new List<StreamDetail>();
        if (root.TryGetProperty("streams", out var streamsEl) && streamsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in streamsEl.EnumerateArray())
            {
                string codecType = GetString(s, "codec_type") ?? "unknown";
                string codecName = GetString(s, "codec_name") ?? "unknown";
                string codecTag = GetString(s, "codec_tag_string") ?? string.Empty;
                bool isAttachedPic = s.TryGetProperty("disposition", out var disp)
                    && disp.TryGetProperty("attached_pic", out var ap)
                    && ap.ValueKind == JsonValueKind.Number
                    && ap.GetInt32() == 1;

                string? tbStr = GetString(s, "time_base");
                double? tbSec = ParseTimeBaseSeconds(tbStr);

                string? lang = null;
                string? title = null;
                string? handler = null;
                if (s.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
                {
                    lang = GetString(tags, "language");
                    title = GetString(tags, "title");
                    handler = GetString(tags, "handler_name");
                }

                bool defaultCopy = ShouldCopyStreamByDefault(codecType, codecName, codecTag);

                streams.Add(new StreamDetail
                {
                    Index = GetInt(s, "index"),
                    CodecType = codecType,
                    CodecName = codecName,
                    CodecTagString = codecTag,
                    Profile = GetString(s, "profile") ?? string.Empty,
                    PixelFormat = GetString(s, "pix_fmt") ?? string.Empty,
                    Width = GetInt(s, "width"),
                    Height = GetInt(s, "height"),
                    HasBFrames = GetInt(s, "has_b_frames"),
                    TimeBase = tbStr ?? string.Empty,
                    TimeBaseSeconds = tbSec,
                    BitrateBps = GetLong(s, "bit_rate"),
                    Channels = GetInt(s, "channels"),
                    SampleRate = GetInt(s, "sample_rate"),
                    ChannelLayout = GetString(s, "channel_layout") ?? string.Empty,
                    Language = lang,
                    Title = title,
                    HandlerName = handler,
                    IsAttachedPic = isAttachedPic,
                    IsDefaultSelected = defaultCopy
                });
            }
        }

        var chapters = new List<MediaChapter>();
        if (root.TryGetProperty("chapters", out var chaptersEl) && chaptersEl.ValueKind == JsonValueKind.Array)
        {
            int idx = 0;
            foreach (var ch in chaptersEl.EnumerateArray())
            {
                double start = GetDouble(ch, "start_time");
                double end = GetDouble(ch, "end_time");
                if (double.IsNaN(start) || double.IsNaN(end) || end <= start) continue;

                string chTitle = $"Chapter {idx + 1}";
                if (ch.TryGetProperty("tags", out var chTags) && chTags.ValueKind == JsonValueKind.Object)
                {
                    string? t = GetString(chTags, "title");
                    if (!string.IsNullOrWhiteSpace(t)) chTitle = t;
                }

                chapters.Add(new MediaChapter
                {
                    Index = idx++,
                    Start = TimeSpan.FromSeconds(Math.Max(0, start)),
                    End = TimeSpan.FromSeconds(Math.Max(0, end)),
                    Title = chTitle
                });
            }
        }

        return new DetailedMediaInfo
        {
            BaseInfo = baseInfo,
            StartTime = TimeSpan.FromSeconds(Math.Max(0, startTimeSec)),
            Streams = streams,
            Chapters = chapters
        };
    }

    public async Task<KeyframeIndex> ProbeKeyframesAsync(
        string filePath,
        int videoStreamIndex,
        string ffprobePath,
        CancellationToken cancellationToken = default)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists)
            throw new FileNotFoundException("Không tìm thấy tệp video.", filePath);

        string cacheKey = $"{Path.GetFullPath(filePath)}|{videoStreamIndex}";
        if (_keyframeCache.TryGetValue(cacheKey, out var cached)
            && cached.FileSizeBytes == fi.Length
            && cached.LastWriteTimeUtc == fi.LastWriteTimeUtc)
        {
            return cached;
        }

        IReadOnlyList<string> args =
        [
            "-v", "error",
            "-select_streams", videoStreamIndex.ToString(CultureInfo.InvariantCulture),
            "-show_packets",
            "-show_entries", "packet=pts_time,dts_time,size,flags",
            "-of", "compact=p=0:nk=0",
            filePath
        ];

        var keyframes = new List<KeyframeEntry>();
        var gopBytes = new List<long>();
        long currentGopBytes = 0;

        var res = await _processRunner.RunStreamingAsync(
            ffprobePath,
            args,
            onStdOutLine: line =>
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                ParseCompactPacketLine(line, out double? pts, out double? dts, out long size, out bool isKeyframe);
                double? effectiveTime = pts ?? dts;
                if (!effectiveTime.HasValue || !double.IsFinite(effectiveTime.Value))
                {
                    currentGopBytes += size;
                    return;
                }

                if (isKeyframe)
                {
                    if (keyframes.Count > 0)
                    {
                        gopBytes.Add(currentGopBytes);
                    }
                    currentGopBytes = size;
                    keyframes.Add(new KeyframeEntry
                    {
                        PtsSeconds = Math.Max(0, effectiveTime.Value),
                        PacketSize = size,
                        IsKeyframe = true
                    });
                }
                else
                {
                    currentGopBytes += size;
                }
            },
            allowGracefulQuit: false,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (res.WasCancelled || cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException("Đọc chỉ mục keyframe đã bị hủy.", cancellationToken);

        if (keyframes.Count > 0)
        {
            gopBytes.Add(currentGopBytes);
        }

        // Deduplicate & ensure monotonic sort by PTS
        var sortedUniqueKfs = new List<KeyframeEntry>(keyframes.Count);
        var sortedGopBytes = new List<long>(gopBytes.Count);
        var indexed = keyframes
            .Select((kf, i) => (Kf: kf, Bytes: i < gopBytes.Count ? gopBytes[i] : 0L))
            .OrderBy(x => x.Kf.PtsSeconds);

        double lastPts = -1;
        foreach (var item in indexed)
        {
            if (Math.Abs(item.Kf.PtsSeconds - lastPts) < 0.000001)
            {
                if (sortedGopBytes.Count > 0)
                    sortedGopBytes[^1] += item.Bytes;
                continue;
            }
            sortedUniqueKfs.Add(item.Kf);
            sortedGopBytes.Add(item.Bytes);
            lastPts = item.Kf.PtsSeconds;
        }

        var index = new KeyframeIndex
        {
            FilePath = filePath,
            FileSizeBytes = fi.Length,
            LastWriteTimeUtc = fi.LastWriteTimeUtc,
            VideoStreamIndex = videoStreamIndex,
            Keyframes = sortedUniqueKfs,
            GopEstimatedBytes = sortedGopBytes
        };

        _keyframeCache[cacheKey] = index;
        return index;
    }

    public static void ParseCompactPacketLine(string line, out double? ptsSeconds, out double? dtsSeconds, out long packetSize, out bool isKeyframe)
    {
        ptsSeconds = null;
        dtsSeconds = null;
        packetSize = 0;
        isKeyframe = false;

        foreach (var part in line.Split('|'))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string key = part[..eq];
            string val = part[(eq + 1)..];

            switch (key)
            {
                case "pts_time":
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && double.IsFinite(p))
                        ptsSeconds = p;
                    break;
                case "dts_time":
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
                        dtsSeconds = d;
                    break;
                case "size":
                    if (long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out long sz) && sz > 0)
                        packetSize = sz;
                    break;
                case "flags":
                    isKeyframe = val.StartsWith('K');
                    break;
            }
        }
    }

    /// <summary>
    /// Ported from LosslessCut shouldCopyStreamByDefault (streams.ts:259).
    /// </summary>
    public static bool ShouldCopyStreamByDefault(string codecType, string codecName, string codecTagString)
    {
        return codecType switch
        {
            "audio" or "attachment" or "video" => true,
            "subtitle" => !string.Equals(codecName, "dvb_teletext", StringComparison.OrdinalIgnoreCase),
            "data" => string.Equals(codecName, "bin_data", StringComparison.OrdinalIgnoreCase)
                      && string.Equals(codecTagString, "gpmd", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static double? ParseTimeBaseSeconds(string? tb)
    {
        if (string.IsNullOrWhiteSpace(tb)) return null;
        string[] parts = tb.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], CultureInfo.InvariantCulture, out double num)
            && double.TryParse(parts[1], CultureInfo.InvariantCulture, out double den)
            && den > 0)
        {
            return num / den;
        }
        return null;
    }

    private static string? GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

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
