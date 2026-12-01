using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Editing;

/// <summary>
/// Pure segment planning and boundary math.
/// Ported and adapted from LosslessCut (segments.ts, dialogs/index.tsx, ffmpeg.ts)
/// using integer TimeSpan ticks to eliminate floating-point drift.
/// </summary>
public static class SegmentPlanner
{
    public const int DefaultMaxSegments = 1000;
    public const long DefaultMinSegmentTicks = TimeSpan.TicksPerMillisecond * 250; // 250 ms minimum

    public static bool IsDurationValid(TimeSpan duration) => duration > TimeSpan.Zero && duration.Ticks > 0;

    /// <summary>
    /// Ported from LosslessCut formatSegNum (segments.ts:273).
    /// </summary>
    public static string FormatSegmentNumber(int segIndex, int totalSegments, int minLength = 4)
    {
        int digits = totalSegments > 0 ? (int)Math.Floor(Math.Log10(totalSegments)) + 1 : 1;
        int width = Math.Max(digits, minLength);
        return (segIndex + 1).ToString().PadLeft(width, '0');
    }

    /// <summary>
    /// Ported from LosslessCut sortSegments (segments.ts:51).
    /// </summary>
    public static IReadOnlyList<SegmentRange> SortSegments(IEnumerable<SegmentRange> segments)
        => segments.OrderBy(s => s.StartTicks).ThenBy(s => s.EndTicks).ToList();

    /// <summary>
    /// Ported from LosslessCut hasAnySegmentOverlap (segments.ts:152).
    /// </summary>
    public static bool HasAnySegmentOverlap(IEnumerable<SegmentRange> segments)
    {
        var sorted = SortSegments(segments.Where(s => !s.IsMarker && s.EndTicks > s.StartTicks));
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].StartTicks < sorted[i - 1].EndTicks)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Ported from LosslessCut combineOverlappingSegments (segments.ts:116).
    /// </summary>
    public static IReadOnlyList<SegmentRange> CombineOverlappingSegments(IEnumerable<SegmentRange> segments)
    {
        var sorted = SortSegments(segments.Where(s => !s.IsMarker));
        if (sorted.Count == 0) return [];

        var result = new List<SegmentRange>();
        var current = sorted[0];

        for (int i = 1; i < sorted.Count; i++)
        {
            var next = sorted[i];
            long currentEnd = Math.Max(current.StartTicks, current.EndTicks);
            if (currentEnd > next.StartTicks)
            {
                long mergedEnd = Math.Max(currentEnd, next.EndTicks);
                current = current with
                {
                    EndTicks = mergedEnd,
                    Label = string.IsNullOrWhiteSpace(current.Label) ? next.Label : current.Label
                };
            }
            else
            {
                result.Add(current);
                current = next;
            }
        }

        result.Add(current);
        return result;
    }

    /// <summary>
    /// Ported from LosslessCut invertSegments (segments.ts:159).
    /// Produces complement intervals (useful for "remove selected segments" / keep gaps).
    /// </summary>
    public static IReadOnlyList<SegmentRange> InvertSegments(
        IEnumerable<SegmentRange> segments,
        bool includeFirstSegment,
        bool includeLastSegment,
        TimeSpan totalDuration)
    {
        var sorted = SortSegments(segments.Where(s => s.EndTicks >= s.StartTicks));
        if (sorted.Count == 0)
        {
            return totalDuration > TimeSpan.Zero
                ? [new SegmentRange { StartTicks = 0, EndTicks = totalDuration.Ticks, Label = "Full" }]
                : [];
        }

        if (HasAnySegmentOverlap(sorted))
            return [];

        var ret = new List<SegmentRange>();

        if (includeFirstSegment && sorted[0].StartTicks > 0)
        {
            ret.Add(new SegmentRange
            {
                StartTicks = 0,
                EndTicks = sorted[0].StartTicks,
                Label = "Part 1"
            });
        }

        for (int i = 1; i < sorted.Count; i++)
        {
            var prev = sorted[i - 1];
            var curr = sorted[i];
            if (curr.StartTicks > prev.EndTicks)
            {
                ret.Add(new SegmentRange
                {
                    StartTicks = prev.EndTicks,
                    EndTicks = curr.StartTicks,
                    Label = prev.Label
                });
            }
        }

        if (includeLastSegment)
        {
            var last = sorted[^1];
            if (last.EndTicks < totalDuration.Ticks)
            {
                ret.Add(new SegmentRange
                {
                    StartTicks = last.EndTicks,
                    EndTicks = totalDuration.Ticks,
                    Label = last.Label
                });
            }
        }

        return ret.Where(s => s.EndTicks > s.StartTicks).ToList();
    }

    /// <summary>
    /// Ported from LosslessCut createNumSegments (dialogs/index.tsx:223) using exact integer tick division.
    /// </summary>
    public static IReadOnlyList<SegmentRange> CreateCountSegments(TimeSpan totalDuration, int count, int maxSegments = DefaultMaxSegments)
    {
        if (!IsDurationValid(totalDuration))
            throw new ArgumentOutOfRangeException(nameof(totalDuration), "Thời lượng video không hợp lệ.");
        if (count < 1 || count > maxSegments)
            throw new ArgumentOutOfRangeException(nameof(count), $"Số phần phải nằm trong khoảng 1..{maxSegments}.");

        long totalTicks = totalDuration.Ticks;
        var list = new List<SegmentRange>(count);
        long prevEnd = 0;

        for (int i = 0; i < count; i++)
        {
            long end = (i == count - 1) ? totalTicks : (totalTicks * (i + 1)) / count;
            if (end > prevEnd)
            {
                list.Add(new SegmentRange
                {
                    StartTicks = prevEnd,
                    EndTicks = end,
                    Label = $"Part {i + 1}"
                });
                prevEnd = end;
            }
        }

        return list;
    }

    /// <summary>
    /// Ported from LosslessCut makeDurationSegments (segments.ts:283) using exact integer ticks.
    /// </summary>
    public static IReadOnlyList<SegmentRange> CreateFixedDurationSegments(TimeSpan totalDuration, TimeSpan segmentDuration, int maxSegments = DefaultMaxSegments)
    {
        if (!IsDurationValid(totalDuration))
            throw new ArgumentOutOfRangeException(nameof(totalDuration), "Thời lượng video không hợp lệ.");
        if (segmentDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(segmentDuration), "Thời lượng mỗi đoạn phải lớn hơn 0.");

        long stepTicks = segmentDuration.Ticks;
        long totalTicks = totalDuration.Ticks;
        long estimatedCount = (totalTicks + stepTicks - 1) / stepTicks;
        if (estimatedCount > maxSegments)
            throw new ArgumentOutOfRangeException(nameof(segmentDuration), $"Số đoạn dự kiến ({estimatedCount}) vượt quá giới hạn tối đa ({maxSegments}).");

        var list = new List<SegmentRange>((int)estimatedCount);
        int idx = 1;
        for (long start = 0; start < totalTicks; start += stepTicks)
        {
            long end = Math.Min(start + stepTicks, totalTicks);
            list.Add(new SegmentRange
            {
                StartTicks = start,
                EndTicks = end,
                Label = $"Part {idx++}"
            });
        }

        return list;
    }

    /// <summary>
    /// Ported and enhanced from LosslessCut createFixedByteSixedSegments (dialogs/index.tsx:363).
    /// Strictly uses 95% of hardLimitBytes as targetBytes. If a KeyframeIndex is available,
    /// refines boundaries using cumulative GOP byte sizes when possible.
    /// </summary>
    public static IReadOnlyList<SegmentRange> CreateTargetSizeSegments(
        TimeSpan totalDuration,
        long sourceBytes,
        long hardLimitBytes,
        KeyframeIndex? keyframeIndex = null,
        int maxSegments = DefaultMaxSegments)
    {
        if (!IsDurationValid(totalDuration))
            throw new ArgumentOutOfRangeException(nameof(totalDuration), "Thời lượng video không hợp lệ.");
        if (hardLimitBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(hardLimitBytes), "Giới hạn dung lượng phải lớn hơn 0.");
        if (sourceBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceBytes), "Dung lượng video nguồn không hợp lệ.");

        // 5% safety margin below strict hard cap
        long targetBytes = (long)Math.Floor(hardLimitBytes * 0.95);
        if (targetBytes <= 0) targetBytes = hardLimitBytes;

        if (sourceBytes < hardLimitBytes)
        {
            return [new SegmentRange { StartTicks = 0, EndTicks = totalDuration.Ticks, Label = "Part 1" }];
        }

        // If we have GOP packet byte estimates, group at keyframes before exceeding ~90% of targetBytes (leaving room for audio/container overhead)
        if (keyframeIndex is { Keyframes.Count: > 1, GopEstimatedBytes.Count: > 0 }
            && keyframeIndex.Keyframes.Count == keyframeIndex.GopEstimatedBytes.Count)
        {
            long packetBudget = (long)(targetBytes * 0.88);
            var gopSegments = new List<SegmentRange>();
            long segStartTicks = 0;
            long accumBytes = 0;
            int partIdx = 1;

            for (int i = 0; i < keyframeIndex.Keyframes.Count; i++)
            {
                long gopBytes = keyframeIndex.GopEstimatedBytes[i];
                long kfTicks = TimeSpan.FromSeconds(Math.Max(0, keyframeIndex.Keyframes[i].PtsSeconds)).Ticks;

                if (i > 0 && accumBytes + gopBytes > packetBudget && kfTicks > segStartTicks)
                {
                    gopSegments.Add(new SegmentRange
                    {
                        StartTicks = segStartTicks,
                        EndTicks = kfTicks,
                        Label = $"Part {partIdx++}"
                    });
                    segStartTicks = kfTicks;
                    accumBytes = 0;

                    if (gopSegments.Count >= maxSegments)
                        throw new InvalidOperationException($"Số phần vượt quá giới hạn tối đa ({maxSegments}).");
                }
                accumBytes += gopBytes;
            }

            if (segStartTicks < totalDuration.Ticks)
            {
                gopSegments.Add(new SegmentRange
                {
                    StartTicks = segStartTicks,
                    EndTicks = totalDuration.Ticks,
                    Label = $"Part {partIdx}"
                });
            }

            if (gopSegments.Count > 0)
                return gopSegments;
        }

        // Fallback: proportional duration estimation (LosslessCut dialogs/index.tsx:363)
        double estimatedSegSeconds = totalDuration.TotalSeconds * ((double)targetBytes / sourceBytes);
        estimatedSegSeconds = Math.Max(0.5, estimatedSegSeconds);
        return CreateFixedDurationSegments(totalDuration, TimeSpan.FromSeconds(estimatedSegSeconds), maxSegments);
    }

    /// <summary>
    /// Aligns split boundaries to shared monotonic keyframes to avoid gaps or overlaps in full split.
    /// </summary>
    public static IReadOnlyList<SegmentPlan> AlignToSharedKeyframes(
        IReadOnlyList<SegmentRange> requestedSegments,
        KeyframeIndex? keyframeIndex,
        TimeSpan totalDuration,
        long sourceBytes,
        IReadOnlyList<int> selectedStreams,
        SplitProcessingMode mode)
    {
        if (requestedSegments.Count == 0)
            return [];

        var plans = new List<SegmentPlan>(requestedSegments.Count);
        var kfs = keyframeIndex?.Keyframes;
        long totalTicks = totalDuration.Ticks;

        // For Lossless / Smart, align internal boundaries to nearest valid keyframe monotonically
        bool alignKeyframes = mode is SplitProcessingMode.Lossless or SplitProcessingMode.Smart && kfs is { Count: > 0 };

        long prevPlannedEndTicks = 0;
        for (int i = 0; i < requestedSegments.Count; i++)
        {
            var req = requestedSegments[i];
            var warnings = new List<string>();

            long plannedStart = i == 0 && req.StartTicks == 0 ? 0 : req.StartTicks;
            long plannedEnd = (i == requestedSegments.Count - 1 && req.EndTicks >= totalTicks) ? totalTicks : req.EndTicks;

            if (alignKeyframes && kfs is not null)
            {
                if (req.StartTicks > 0)
                {
                    // If contiguous with previous segment, share exact boundary!
                    if (i > 0 && req.StartTicks == requestedSegments[i - 1].EndTicks)
                    {
                        plannedStart = prevPlannedEndTicks;
                    }
                    else
                    {
                        long snappedStart = FindNearestKeyframeTicks(kfs, req.StartTicks, prevPlannedEndTicks, totalTicks);
                        if (snappedStart != req.StartTicks)
                        {
                            warnings.Add($"Mốc đầu dịch sang keyframe gần nhất ({TimeSpan.FromTicks(snappedStart):hh\\:mm\\:ss\\.fff}).");
                        }
                        plannedStart = snappedStart;
                    }
                }

                if (req.EndTicks < totalTicks)
                {
                    long minValidEnd = Math.Min(totalTicks, plannedStart + DefaultMinSegmentTicks);
                    long snappedEnd = FindNearestKeyframeTicks(kfs, req.EndTicks, minValidEnd, totalTicks);
                    if (snappedEnd <= plannedStart)
                    {
                        snappedEnd = req.EndTicks;
                        warnings.Add("Không tìm thấy keyframe phù hợp trong đoạn; có thể cần Smart Re-encode.");
                    }
                    else if (snappedEnd != req.EndTicks)
                    {
                        warnings.Add($"Mốc cuối dịch sang keyframe gần nhất ({TimeSpan.FromTicks(snappedEnd):hh\\:mm\\:ss\\.fff}).");
                    }
                    plannedEnd = snappedEnd;
                }
            }

            if (plannedEnd <= plannedStart)
                plannedEnd = Math.Min(totalTicks, plannedStart + DefaultMinSegmentTicks);

            prevPlannedEndTicks = plannedEnd;

            long? estBytes = EstimateSegmentBytes(sourceBytes, totalDuration, TimeSpan.FromTicks(plannedEnd - plannedStart));
            var plannedRange = req with { StartTicks = plannedStart, EndTicks = plannedEnd };

            plans.Add(new SegmentPlan
            {
                PartNumber = i + 1,
                RequestedRange = req,
                PlannedRange = plannedRange,
                EstimatedBytes = estBytes,
                EffectiveMode = mode,
                SelectedStreamIndices = selectedStreams,
                Warnings = warnings
            });
        }

        return plans;
    }

    public static long? EstimateSegmentBytes(long sourceBytes, TimeSpan totalDuration, TimeSpan segmentDuration)
    {
        if (sourceBytes <= 0 || totalDuration <= TimeSpan.Zero || segmentDuration <= TimeSpan.Zero)
            return null;
        double ratio = Math.Clamp(segmentDuration.TotalSeconds / totalDuration.TotalSeconds, 0.0, 1.0);
        return (long)Math.Round(sourceBytes * ratio);
    }

    /// <summary>
    /// Ported from LosslessCut findKeyframeNearTime (ffmpeg.ts:122) bounded to [minTicks, maxTicks].
    /// </summary>
    private static long FindNearestKeyframeTicks(IReadOnlyList<KeyframeEntry> keyframes, long targetTicks, long minTicks, long maxTicks)
    {
        long bestTicks = Math.Clamp(targetTicks, minTicks, maxTicks);
        long bestDiff = long.MaxValue;

        foreach (var kf in keyframes)
        {
            long kfTicks = TimeSpan.FromSeconds(Math.Max(0, kf.PtsSeconds)).Ticks;
            if (kfTicks < minTicks || kfTicks > maxTicks) continue;

            long diff = Math.Abs(kfTicks - targetTicks);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestTicks = kfTicks;
            }
        }

        return bestTicks;
    }

    public static bool TryParseTimecode(string? text, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string trimmed = text.Trim();
        if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds)
            && double.IsFinite(seconds) && seconds >= 0)
        {
            result = TimeSpan.FromSeconds(seconds);
            return true;
        }

        if (TimeSpan.TryParse(trimmed, System.Globalization.CultureInfo.InvariantCulture, out var ts) && ts >= TimeSpan.Zero)
        {
            result = ts;
            return true;
        }

        return false;
    }
}
