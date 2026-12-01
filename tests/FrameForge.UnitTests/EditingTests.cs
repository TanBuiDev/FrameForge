using FrameForge.Application.Editing;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using FrameForge.Multimedia.Editing;
using Xunit;

namespace FrameForge.UnitTests;

public sealed class SegmentPlannerAndUpstreamPortTests
{
    [Fact]
    public void FormatSegmentNumber_MatchesUpstreamLosslessCutCases()
    {
        Assert.Equal("1", SegmentPlanner.FormatSegmentNumber(0, 9, 0));
        Assert.Equal("01", SegmentPlanner.FormatSegmentNumber(0, 10, 0));
        Assert.Equal("01", SegmentPlanner.FormatSegmentNumber(0, 10, 2));
        Assert.Equal("001", SegmentPlanner.FormatSegmentNumber(0, 10, 3));
        Assert.Equal("0001", SegmentPlanner.FormatSegmentNumber(0, 10));
    }

    [Fact]
    public void HasAnySegmentOverlap_MatchesUpstreamCases()
    {
        Assert.False(SegmentPlanner.HasAnySegmentOverlap([
            new SegmentRange { StartTicks = 0, EndTicks = TimeSpan.FromSeconds(1).Ticks }
        ]));

        Assert.False(SegmentPlanner.HasAnySegmentOverlap([
            new SegmentRange { StartTicks = 0, EndTicks = TimeSpan.FromSeconds(1).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(1).Ticks, EndTicks = TimeSpan.FromSeconds(2).Ticks }
        ]));

        Assert.True(SegmentPlanner.HasAnySegmentOverlap([
            new SegmentRange { StartTicks = 0, EndTicks = TimeSpan.FromSeconds(1).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(0.5).Ticks, EndTicks = TimeSpan.FromSeconds(2).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(2).Ticks, EndTicks = TimeSpan.FromSeconds(3).Ticks }
        ]));
    }

    [Fact]
    public void CombineOverlappingSegments_MergesOverlapping_PreservesAdjacent()
    {
        var merged = SegmentPlanner.CombineOverlappingSegments([
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(1).Ticks, EndTicks = TimeSpan.FromSeconds(2).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(1.5).Ticks, EndTicks = TimeSpan.FromSeconds(3).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(4).Ticks, EndTicks = TimeSpan.FromSeconds(5).Ticks }
        ]);

        Assert.Equal(2, merged.Count);
        Assert.Equal(1, merged[0].StartSeconds);
        Assert.Equal(3, merged[0].EndSeconds);
        Assert.Equal(4, merged[1].StartSeconds);
        Assert.Equal(5, merged[1].EndSeconds);
    }

    [Fact]
    public void InvertSegments_ProducesExactComplements_AndRejectsOverlaps()
    {
        var total = TimeSpan.FromSeconds(100);
        var inverted = SegmentPlanner.InvertSegments([
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(10).Ticks, EndTicks = TimeSpan.FromSeconds(20).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(40).Ticks, EndTicks = TimeSpan.FromSeconds(50).Ticks }
        ], true, true, total);

        Assert.Equal(3, inverted.Count);
        Assert.Equal((0d, 10d), (inverted[0].StartSeconds, inverted[0].EndSeconds));
        Assert.Equal((20d, 40d), (inverted[1].StartSeconds, inverted[1].EndSeconds));
        Assert.Equal((50d, 100d), (inverted[2].StartSeconds, inverted[2].EndSeconds));

        var overlapped = SegmentPlanner.InvertSegments([
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(2).Ticks, EndTicks = TimeSpan.FromSeconds(5).Ticks },
            new SegmentRange { StartTicks = TimeSpan.FromSeconds(3).Ticks, EndTicks = TimeSpan.FromSeconds(4).Ticks }
        ], true, true, total);
        Assert.Empty(overlapped);
    }

    [Fact]
    public void CreateCountSegments_ExactBoundaryCover_ZeroGapsZeroOverlaps()
    {
        var dur = TimeSpan.FromSeconds(100.123);
        var segs = SegmentPlanner.CreateCountSegments(dur, 7);

        Assert.Equal(7, segs.Count);
        Assert.Equal(0, segs[0].StartTicks);
        Assert.Equal(dur.Ticks, segs[^1].EndTicks);
        for (int i = 1; i < segs.Count; i++)
        {
            Assert.Equal(segs[i - 1].EndTicks, segs[i].StartTicks);
        }
    }

    [Fact]
    public void CreateFixedDurationSegments_HandlesRemainder_AndRejectsOverflow()
    {
        var dur = TimeSpan.FromSeconds(65);
        var segs = SegmentPlanner.CreateFixedDurationSegments(dur, TimeSpan.FromSeconds(20));

        Assert.Equal(4, segs.Count);
        Assert.Equal(20, segs[0].DurationSeconds);
        Assert.Equal(5, segs[^1].DurationSeconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentPlanner.CreateFixedDurationSegments(TimeSpan.Zero, TimeSpan.FromSeconds(10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentPlanner.CreateFixedDurationSegments(dur, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentPlanner.CreateFixedDurationSegments(TimeSpan.FromHours(10), TimeSpan.FromSeconds(1), maxSegments: 100));
    }

    [Fact]
    public void CreateTargetSizeSegments_UsesDecimalMB_AndMonotonicSharedKeyframes()
    {
        var dur = TimeSpan.FromSeconds(120);
        // 20 MB decimal = 20,000,000 bytes (not 20 MiB = 20,971,520)
        var kfs = new KeyframeIndex
        {
            FilePath = "test.mp4",
            Keyframes = Enumerable.Range(0, 24).Select(i => new KeyframeEntry { PtsSeconds = i * 5.0, IsKeyframe = true }).ToList(),
            GopEstimatedBytes = Enumerable.Repeat(4_500_000L, 24).ToList()
        };

        var raw = SegmentPlanner.CreateTargetSizeSegments(dur, sourceBytes: 108_000_000L, hardLimitBytes: 20_000_000L, keyframeIndex: kfs);
        Assert.True(raw.Count >= 6);

        var aligned = SegmentPlanner.AlignToSharedKeyframes(raw, kfs, dur, 108_000_000L, [0, 1], SplitProcessingMode.Smart);
        Assert.Equal(raw.Count, aligned.Count);
        Assert.Equal(0, aligned[0].PlannedRange.StartTicks);
        Assert.Equal(dur.Ticks, aligned[^1].PlannedRange.EndTicks);
        for (int i = 1; i < aligned.Count; i++)
        {
            Assert.Equal(aligned[i - 1].PlannedRange.EndTicks, aligned[i].PlannedRange.StartTicks);
        }
    }

    [Fact]
    public void TryParseTimecode_SupportsSecondsAndHhMmSs()
    {
        Assert.True(SegmentPlanner.TryParseTimecode("12.5", out var t1));
        Assert.Equal(12.5, t1.TotalSeconds, 3);

        Assert.True(SegmentPlanner.TryParseTimecode("01:02:03.500", out var t2));
        Assert.Equal(new TimeSpan(0, 1, 2, 3, 500), t2);

        Assert.False(SegmentPlanner.TryParseTimecode("NaN", out _));
        Assert.False(SegmentPlanner.TryParseTimecode("-5", out _));
    }
}

public sealed class EditingDetectionAndCommandTests
{
    [Fact]
    public void ParseBlackDetectLine_MatchesUpstreamVitestCases()
    {
        var mac = DetectionService.ParseBlackDetectLine("[Parsed_blackdetect_0 @ 0x5581e0c2e540] black_start:3.5 black_end:5 black_duration:1.5");
        Assert.NotNull(mac);
        Assert.Equal((3.5, 5.0), mac!.Value);

        var win = DetectionService.ParseBlackDetectLine("[Parsed_blackdetect_0 @ 00000244af592040] black_start:0 black_end:2.04 black_duration:2.04");
        Assert.NotNull(win);
        Assert.Equal((0.0, 2.04), win!.Value);

        Assert.Null(DetectionService.ParseBlackDetectLine("[Parsed_blackdetect_0 @ 0x5581e0c2e540] something else"));
    }

    [Fact]
    public void ParseSilenceDetectLine_MatchesUpstreamVitestCases()
    {
        var mac = DetectionService.ParseSilenceDetectLine("[Parsed_silencedetect_0 @ 0x5581e0c2e540] silence_end: 10 | silence_duration: 2.5");
        Assert.NotNull(mac);
        Assert.Equal((7.5, 10.0), mac!.Value);

        var win = DetectionService.ParseSilenceDetectLine("[Parsed_silencedetect_0 @ 00000244AF592040] silence_end: 3.5 | silence_duration: 1.5");
        Assert.NotNull(win);
        Assert.Equal((2.0, 3.5), win!.Value);

        var clamped = DetectionService.ParseSilenceDetectLine("[Parsed_silencedetect_1 @ 0x5581e0c2e540] silence_end: 1.522268 | silence_duration: 1.522426");
        Assert.NotNull(clamped);
        Assert.Equal(0.0, clamped!.Value.Start);
        Assert.Equal(1.522268, clamped.Value.End, 6);

        Assert.Null(DetectionService.ParseSilenceDetectLine("[Parsed_silencedetect_0 @ 0x5581e0c2e540] silence_start: 7.5"));
    }

    [Fact]
    public void BuildConcatManifestText_EscapesSingleQuotes_AndRejectsUnsafePaths()
    {
        string pathWithQuote = @"C:\Videos\Tan's Clip tiếng Việt.mp4";
        string manifest = EditingCommandBuilder.BuildConcatManifestText([pathWithQuote]);

        Assert.Contains(@"file 'file:C:\Videos\Tan'\''s Clip tiếng Việt.mp4'", manifest);
        Assert.Throws<ArgumentException>(() => EditingCommandBuilder.BuildConcatManifestText(["bad\npath.mp4"]));
        Assert.Throws<ArgumentException>(() => EditingCommandBuilder.BuildConcatManifestText(["bad\0path.mp4"]));
    }

    [Fact]
    public void KeyframeSeekCompensation_AndAvoidNegativeTs_MatchUpstreamRules()
    {
        var streamsWithB = new[] { new StreamDetail { Index = 0, CodecType = "video", HasBFrames = 2 } };
        double comp = EditingCommandBuilder.GetKeyframeCutSeekCompensation("matroska,webm", streamsWithB, 10.0);
        Assert.True(comp > 0.13 && comp < 0.14);

        double noCompMp4 = EditingCommandBuilder.GetKeyframeCutSeekCompensation("mov,mp4,m4a", streamsWithB, 10.0);
        Assert.Equal(0, noCompMp4);

        var withCover = new[]
        {
            new StreamDetail { Index = 0, CodecType = "video", IsAttachedPic = false },
            new StreamDetail { Index = 1, CodecType = "video", IsAttachedPic = true }
        };
        Assert.Equal("auto", EditingCommandBuilder.GetEffectiveAvoidNegativeTs(withCover));
        Assert.Equal("make_zero", EditingCommandBuilder.GetEffectiveAvoidNegativeTs([withCover[0]]));
    }

    [Fact]
    public void ParseCompactPacketLine_ExtractsPtsSizeAndKeyframe()
    {
        EditingProbeService.ParseCompactPacketLine("pts_time=12.500000|dts_time=12.400000|size=45120|flags=K__", out double? pts, out double? dts, out long size, out bool isKf);
        Assert.Equal(12.5, pts);
        Assert.Equal(12.4, dts);
        Assert.Equal(45120, size);
        Assert.True(isKf);
    }
}
