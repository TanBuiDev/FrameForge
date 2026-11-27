using FrameForge.Application.Planning;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using FrameForge.Infrastructure.Storage;
using FrameForge.Multimedia.Commands;
using FrameForge.Multimedia.Parsing;
using Xunit;

namespace FrameForge.UnitTests;

public sealed class TargetSizeCalculatorTests
{
    private static MediaInfo CreateSampleMedia(double durationSec = 60, int width = 1920, int height = 1080, long sizeBytes = 85_000_000, bool hasAudio = true) => new()
    {
        FilePath = "sample.mp4",
        FileName = "sample.mp4",
        FileSizeBytes = sizeBytes,
        Duration = TimeSpan.FromSeconds(durationSec),
        Width = width,
        Height = height,
        FrameRate = 60,
        VideoCodec = "h264",
        HasAudio = hasAudio,
        AudioCodec = hasAudio ? "aac" : null
    };

    [Fact]
    public void Calculate_AntigravityPreset_60s1080p_ReturnsOptimalBudgetUnder20MB()
    {
        var media = CreateSampleMedia(durationSec: 60, width: 1920, height: 1080, sizeBytes: 90_000_000);
        var result = TargetSizeCalculator.Calculate(
            media, targetBytes: 19_000_000, hardLimitBytes: 20_000_000,
            stripAudio: true, audioBitrateKbps: 64,
            outputWidth: 1920, outputHeight: 1080, outputFps: 15, optimizeForScreenText: true);

        Assert.Equal(FeasibilityLevel.Optimal, result.Feasibility);
        Assert.Equal(0, result.AudioBitrateBps);
        Assert.True(result.VideoBitrateBps > 2_000_000 && result.VideoBitrateBps < 2_600_000);
        Assert.False(result.IsSourceAlreadyUnderLimit);
    }

    [Fact]
    public void Calculate_ImpossibleTarget_4KLongVideo_Into5MB_ReturnsInfeasibleWithRecommendations()
    {
        var media = CreateSampleMedia(durationSec: 3600, width: 3840, height: 2160, sizeBytes: 1_500_000_000, hasAudio: true);
        var result = TargetSizeCalculator.Calculate(
            media, targetBytes: 5_000_000, hardLimitBytes: 5_000_000,
            stripAudio: false, audioBitrateKbps: 128,
            outputWidth: 3840, outputHeight: 2160, outputFps: 30, optimizeForScreenText: true);

        Assert.Equal(FeasibilityLevel.Infeasible, result.Feasibility);
        Assert.NotEmpty(result.Warnings);
        Assert.NotEmpty(result.Recommendations);
    }

    [Fact]
    public void Calculate_SourceAlreadyUnderLimit_SetsWarningFlag()
    {
        var media = CreateSampleMedia(durationSec: 20, sizeBytes: 8_000_000);
        var result = TargetSizeCalculator.Calculate(
            media, targetBytes: 19_000_000, hardLimitBytes: 20_000_000,
            stripAudio: true, audioBitrateKbps: 64,
            outputWidth: 1920, outputHeight: 1080, outputFps: 15, optimizeForScreenText: true);

        Assert.True(result.IsSourceAlreadyUnderLimit);
        Assert.Contains(result.Warnings, w => w.Contains("đã nhỏ hơn", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CalculateRetryVideoBitrate_ReducesProportionallyWithSafetyMargin()
    {
        long retryBps = TargetSizeCalculator.CalculateRetryVideoBitrate(
            previousVideoBitrateBps: 2_000_000,
            actualOutputBytes: 22_000_000,
            targetBytes: 19_000_000);

        Assert.True(retryBps < 1_750_000 && retryBps > 1_500_000);
    }
}

public sealed class PlannerAndCompatibilityTests
{
    [Fact]
    public void ResolveOutputDimensions_NeverUpscales_AndEnforcesEvenDimensions()
    {
        var (w1, h1, scaled1) = CompressionPlanner.ResolveOutputDimensions(1280, 720, maxWidth: 1920, maxHeight: 1080);
        Assert.Equal(1280, w1);
        Assert.Equal(720, h1);
        Assert.False(scaled1);

        var (w2, h2, scaled2) = CompressionPlanner.ResolveOutputDimensions(3840, 2160, maxWidth: 1920, maxHeight: 1080);
        Assert.Equal(1920, w2);
        Assert.Equal(1080, h2);
        Assert.True(scaled2);

        // Portrait video preserves portrait aspect ratio
        var (w3, h3, scaled3) = CompressionPlanner.ResolveOutputDimensions(1080, 1920, maxWidth: 1280, maxHeight: 1280);
        Assert.True(h3 > w3);
        Assert.Equal(0, w3 % 2);
        Assert.Equal(0, h3 % 2);
        Assert.True(scaled3);
    }

    [Fact]
    public void CompatibilityChecker_RejectsWebMWithH264_AndAllowsMkvToMp4Remux()
    {
        var webmH264 = CompatibilityChecker.Check(OutputContainer.WebM, VideoCodecChoice.H264, AudioCodecChoice.Opus);
        Assert.False(webmH264.IsCompatible);

        var source = new MediaInfo
        {
            FilePath = "test.mkv",
            FileName = "test.mkv",
            VideoCodec = "h264",
            HasAudio = true,
            AudioCodec = "aac",
            Width = 1920,
            Height = 1080,
            Duration = TimeSpan.FromSeconds(10)
        };
        var remux = CompatibilityChecker.Check(OutputContainer.Mp4, VideoCodecChoice.Copy, AudioCodecChoice.Copy, source);
        Assert.True(remux.IsCompatible);
        Assert.True(remux.CanStreamCopy);
    }

    [Fact]
    public void BuiltInPresets_ContainsAntigravityUnder20MB_WithExactConstraints()
    {
        var preset = BuiltInPresets.All.Single(p => p.Id == BuiltInPresets.AntigravityUnder20MbId);
        Assert.Equal(20_000_000L, preset.HardLimitBytes);
        Assert.Equal(19_000_000L, preset.TargetBytes);
        Assert.Equal(OutputContainer.Mp4, preset.Container);
        Assert.Equal(VideoCodecChoice.H264, preset.VideoCodec);
        Assert.Equal("yuv420p", preset.PixelFormat);
        Assert.True(preset.StripAudio);
        Assert.True(preset.PreferTwoPass);
        Assert.True(preset.OptimizeForScreenText);
        Assert.Equal(15, preset.TargetFps);
    }
}

public sealed class ProgressParserAndCommandBuilderTests
{
    [Fact]
    public void ProgressParser_TwoPass_NeverReports100PercentInsideFFmpeg()
    {
        var pass1 = new ProgressParser(TimeSpan.FromSeconds(100), passNumber: 1, totalPasses: 2, encoderName: "libx264");
        pass1.FeedLine("out_time_us=50000000");
        pass1.FeedLine("fps=120.5");
        pass1.FeedLine("speed=4.0x");
        var snap1 = pass1.FeedLine("progress=continue");
        Assert.NotNull(snap1);
        Assert.InRange(snap1!.Percentage, 17.0, 18.0);
        Assert.Equal(1, snap1.PassNumber);

        var pass2 = new ProgressParser(TimeSpan.FromSeconds(100), passNumber: 2, totalPasses: 2, encoderName: "libx264");
        pass2.FeedLine("out_time_us=100000000");
        var snapEnd = pass2.FeedLine("progress=end");
        Assert.NotNull(snapEnd);
        Assert.Equal(95.0, snapEnd!.Percentage); // Strictly capped at 95% until OutputValidator!
    }

    [Fact]
    public void CommandBuilder_NeverUsesFileSizeTruncationFlag_AndUsesSafeArguments()
    {
        var plan = new EncodingPlan
        {
            InputFilePath = @"C:\Videos\Bản ghi màn hình tiếng Việt.mp4",
            OutputFilePath = @"C:\Videos\Bản ghi màn hình tiếng Việt_antigravity.mp4",
            TempOutputFilePath = @"C:\Videos\.frameforge_tmp_123.mp4",
            PassLogPrefix = @"C:\Temp\pass_123",
            Mode = CompressionMode.TargetFileSize,
            Container = OutputContainer.Mp4,
            VideoEncoder = "libx264",
            VideoBitrateBps = 1_500_000,
            MaxRateBps = 1_875_000,
            BufSizeBps = 3_000_000,
            TargetFps = 15,
            OutputWidth = 1920,
            OutputHeight = 1080,
            UseTwoPass = true,
            StripAudio = true,
            OptimizeForScreenText = true,
            HardLimitBytes = 20_000_000,
            TargetBytes = 19_000_000
        };

        var p1 = FFmpegCommandBuilder.BuildPass1Arguments(plan);
        var p2 = FFmpegCommandBuilder.BuildOutputArguments(plan, passNumber: 2);

        Assert.DoesNotContain("-fs", p1);
        Assert.DoesNotContain("-fs", p2);
        Assert.Contains("-progress", p2);
        Assert.Contains("pipe:1", p2);
        Assert.Contains("-fps_mode", p2);
        Assert.Contains("cfr", p2);
        Assert.Contains("-movflags", p2);
        Assert.Contains("+faststart", p2);
        Assert.Contains(plan.InputFilePath, p2);
    }

    [Fact]
    public void TempFileManager_NeverOverwritesSource_AndAutoIncrementsOnCollision()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ff_unit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string source = Path.Combine(tempDir, "clip tiếng việt.mp4");
            File.WriteAllText(source, "dummy");

            var mgr = new TempFileManager(tempDir);
            string first = mgr.ResolveOutputPath(source, null, "_antigravity", ".mp4", ConflictPolicy.AutoRename);
            Assert.NotEqual(source, first);
            Assert.EndsWith("clip tiếng việt_antigravity.mp4", first);

            File.WriteAllText(first, "existing");
            string second = mgr.ResolveOutputPath(source, null, "_antigravity", ".mp4", ConflictPolicy.AutoRename);
            Assert.EndsWith("clip tiếng việt_antigravity (2).mp4", second);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
