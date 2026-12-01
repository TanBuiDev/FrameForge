using System.Globalization;
using System.Text;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Multimedia.Editing;

/// <summary>
/// Builds safe FFmpeg ArgumentLists for lossless cutting, segment muxer splitting,
/// concat demuxer merging, and experimental hybrid smart-cut.
/// Incorporates verified LosslessCut workarounds (streams.ts & useFfmpegOperations.ts).
/// </summary>
public static class EditingCommandBuilder
{
    public static string GetMuxerFormatName(OutputContainer container) => container switch
    {
        OutputContainer.Mp4 => "mp4",
        OutputContainer.Mkv => "matroska",
        OutputContainer.WebM => "webm",
        OutputContainer.Mov => "mov",
        _ => "mp4"
    };

    /// <summary>
    /// Ported from LosslessCut getKeyframeCutSeekCompensation (streams.ts:346).
    /// Undoes FFmpeg's 3/23s earlier seek heuristic on Matroska/WebM with B-frames.
    /// </summary>
    public static double GetKeyframeCutSeekCompensation(string? formatName, IReadOnlyList<StreamDetail> streams, double cutFromSeconds)
    {
        if (cutFromSeconds <= 0 || string.IsNullOrWhiteSpace(formatName))
            return 0;

        bool isMatroska = formatName.Split(',').Any(f =>
            f.Trim().Equals("matroska", StringComparison.OrdinalIgnoreCase)
            || f.Trim().Equals("webm", StringComparison.OrdinalIgnoreCase));

        bool hasBFrames = streams.Any(s => s.HasBFrames > 0);
        return (isMatroska && hasBFrames) ? (3.0 / 23.0 + 0.001) : 0;
    }

    /// <summary>
    /// Ported from LosslessCut getEffectiveAvoidNegativeTs (streams.ts:330).
    /// </summary>
    public static string GetEffectiveAvoidNegativeTs(IReadOnlyList<StreamDetail> selectedStreams)
    {
        bool hasAttachedPic = selectedStreams.Any(s => s.IsAttachedPic);
        return hasAttachedPic ? "auto" : "make_zero";
    }

    public static IReadOnlyList<string> BuildLosslessCutArguments(
        string inputPath,
        string tempOutputPath,
        OutputContainer container,
        TimeSpan cutFrom,
        TimeSpan cutTo,
        TimeSpan totalDuration,
        DetailedMediaInfo detailedInfo,
        IReadOnlyList<int> selectedStreamIndices)
    {
        var selectedStreams = detailedInfo.Streams
            .Where(s => selectedStreamIndices.Contains(s.Index))
            .ToList();

        bool cuttingStart = cutFrom > TimeSpan.FromMilliseconds(10);
        bool cuttingEnd = cutTo < totalDuration - TimeSpan.FromMilliseconds(10);

        double cutFromSec = Math.Max(0, cutFrom.TotalSeconds);
        double cutLenSec = Math.Max(0.05, (cutTo - cutFrom).TotalSeconds);

        double seekComp = cuttingStart
            ? GetKeyframeCutSeekCompensation(detailedInfo.BaseInfo.ContainerFormat, selectedStreams, cutFromSec)
            : 0;

        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats"
        };

        if (cuttingStart)
        {
            args.Add("-ss");
            args.Add((cutFromSec + seekComp).ToString("0.######", CultureInfo.InvariantCulture));
            if (seekComp > 0)
            {
                args.Add("-itsoffset");
                args.Add(seekComp.ToString("0.######", CultureInfo.InvariantCulture));
            }
        }

        args.Add("-i");
        args.Add(inputPath);

        if (cuttingEnd)
        {
            args.Add("-t");
            args.Add(cutLenSec.ToString("0.######", CultureInfo.InvariantCulture));
        }

        if (selectedStreamIndices.Count > 0)
        {
            foreach (int idx in selectedStreamIndices)
            {
                args.Add("-map");
                args.Add($"0:{idx}");
            }
        }
        else
        {
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add("0:a?");
        }

        args.Add("-c");
        args.Add("copy");

        if (cuttingStart)
        {
            args.Add("-avoid_negative_ts");
            args.Add(GetEffectiveAvoidNegativeTs(selectedStreams));
        }

        args.Add("-ignore_unknown");

        if (container is OutputContainer.Mp4 or OutputContainer.Mov)
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        args.Add("-f");
        args.Add(GetMuxerFormatName(container));
        args.Add(tempOutputPath);

        return args;
    }

    public static IReadOnlyList<string> BuildSegmentMuxerSplitArguments(
        string inputPath,
        string stagingPatternPath,
        string segmentListCsvPath,
        OutputContainer container,
        IReadOnlyList<double> splitTimesSeconds,
        IReadOnlyList<int> selectedStreamIndices,
        int referenceVideoStreamIndex)
    {
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats",
            "-i", inputPath
        };

        if (selectedStreamIndices.Count > 0)
        {
            foreach (int idx in selectedStreamIndices)
            {
                args.Add("-map");
                args.Add($"0:{idx}");
            }
        }
        else
        {
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add("0:a?");
        }

        args.Add("-c");
        args.Add("copy");
        args.Add("-ignore_unknown");
        args.Add("-f");
        args.Add("segment");

        if (splitTimesSeconds.Count > 0)
        {
            args.Add("-segment_times");
            args.Add(string.Join(",", splitTimesSeconds.Select(t => t.ToString("0.######", CultureInfo.InvariantCulture))));
        }

        args.Add("-reset_timestamps");
        args.Add("1");
        args.Add("-reference_stream");
        args.Add($"0:{referenceVideoStreamIndex}");
        args.Add("-segment_list");
        args.Add(segmentListCsvPath);
        args.Add("-segment_list_type");
        args.Add("csv");
        args.Add("-segment_format");
        args.Add(GetMuxerFormatName(container));

        if (container is OutputContainer.Mp4 or OutputContainer.Mov)
        {
            args.Add("-segment_format_options");
            args.Add("movflags=+faststart");
        }

        args.Add(stagingPatternPath);
        return args;
    }

    /// <summary>
    /// Builds FFmpeg concat demuxer manifest text safely.
    /// Rejects CR/LF/NUL characters and escapes single quotes per FFmpeg concat syntax.
    /// Ported from LosslessCut useFfmpegOperations.ts:237.
    /// </summary>
    public static string BuildConcatManifestText(IReadOnlyList<string> localFilePaths)
    {
        if (localFilePaths.Count == 0)
            throw new ArgumentException("Danh sách tệp ghép không được rỗng.", nameof(localFilePaths));

        var sb = new StringBuilder();
        foreach (string rawPath in localFilePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                throw new ArgumentException("Đường dẫn tệp ghép không hợp lệ.");

            if (rawPath.IndexOfAny(['\r', '\n', '\0']) >= 0)
                throw new ArgumentException($"Đường dẫn chứa ký tự điều khiển không an toàn: {rawPath}");

            string fullPath = Path.GetFullPath(rawPath);
            if (!Path.IsPathRooted(fullPath))
                throw new ArgumentException($"Chỉ hỗ trợ tệp cục bộ: {rawPath}");

            string escaped = fullPath.Replace("'", @"'\''");
            sb.Append("file 'file:").Append(escaped).Append('\'').Append('\n');
        }

        return sb.ToString();
    }

    public static IReadOnlyList<string> BuildConcatStdinArguments(
        string tempOutputPath,
        OutputContainer container,
        string? metadataSourcePath = null,
        IReadOnlyList<int>? selectedStreamIndices = null)
    {
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats",
            "-f", "concat",
            "-safe", "0",
            "-protocol_whitelist", "file,pipe,fd",
            "-i", "-"
        };

        if (!string.IsNullOrWhiteSpace(metadataSourcePath))
        {
            args.Add("-i");
            args.Add(metadataSourcePath);
        }

        if (selectedStreamIndices is { Count: > 0 })
        {
            foreach (int idx in selectedStreamIndices)
            {
                args.Add("-map");
                args.Add($"0:{idx}");
            }
        }
        else
        {
            args.Add("-map");
            args.Add("0");
        }

        args.Add("-c");
        args.Add("copy");
        args.Add("-ignore_unknown");

        if (!string.IsNullOrWhiteSpace(metadataSourcePath))
        {
            args.Add("-map_metadata");
            args.Add("1");
        }

        if (container is OutputContainer.Mp4 or OutputContainer.Mov)
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        args.Add("-f");
        args.Add(GetMuxerFormatName(container));
        args.Add(tempOutputPath);

        return args;
    }

    /// <summary>
    /// Ported from LosslessCut cutEncodeSmartPart (useFfmpegOperations.ts:511).
    /// Encodes only the leading non-keyframe GOP [cutFrom .. nextKeyframe] matching source codec & bitrate.
    /// </summary>
    public static IReadOnlyList<string> BuildHybridLeadingPartArguments(
        string inputPath,
        string tempPartPath,
        OutputContainer container,
        double cutFromSeconds,
        double cutToSeconds,
        string videoEncoder,
        long videoBitrateBps,
        int hasBFrames,
        IReadOnlyList<int> selectedStreamIndices,
        int videoStreamIndex)
    {
        double len = Math.Max(0.04, cutToSeconds - cutFromSeconds);
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-progress", "pipe:1",
            "-nostats",
            "-ss", cutFromSeconds.ToString("0.######", CultureInfo.InvariantCulture),
            "-i", inputPath,
            "-ss", "0",
            "-t", len.ToString("0.######", CultureInfo.InvariantCulture)
        };

        int outIdx = 0;
        foreach (int idx in selectedStreamIndices)
        {
            args.Add("-map");
            args.Add($"0:{idx}");
            if (idx == videoStreamIndex)
            {
                args.Add($"-c:{outIdx}");
                args.Add(videoEncoder);
                args.Add($"-b:{outIdx}");
                args.Add(Math.Max(200_000, videoBitrateBps).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                args.Add($"-c:{outIdx}");
                args.Add("copy");
            }
            outIdx++;
        }

        args.Add("-ignore_unknown");
        if (hasBFrames > 0)
        {
            args.Add("-bf");
            args.Add(hasBFrames.ToString(CultureInfo.InvariantCulture));
        }

        args.Add("-f");
        args.Add(GetMuxerFormatName(container));
        args.Add(tempPartPath);
        return args;
    }
}
