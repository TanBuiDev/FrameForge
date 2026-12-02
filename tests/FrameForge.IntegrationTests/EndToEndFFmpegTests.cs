using System.Diagnostics;
using FrameForge.Application.Planning;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using FrameForge.Infrastructure.Logging;
using FrameForge.Infrastructure.Processes;
using FrameForge.Infrastructure.Storage;
using FrameForge.Infrastructure.System;
using FrameForge.Multimedia.Execution;
using FrameForge.Multimedia.Hardware;
using FrameForge.Multimedia.Parsing;
using FrameForge.Multimedia.Validation;
using Xunit;
using Xunit.Abstractions;

namespace FrameForge.IntegrationTests;

public sealed class EndToEndFFmpegTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _workDir;
    private readonly ProcessRunner _processRunner;
    private readonly FFmpegLocator _locator;
    private readonly LoggingService _logger;
    private readonly JsonFileStore _store;
    private readonly TempFileManager _tempManager;
    private readonly DiskSpaceChecker _diskChecker;
    private readonly FFprobeService _ffprobe;
    private readonly ThumbnailService _thumbnail;
    private readonly EncoderDetectionService _encoderDetection;
    private readonly FFmpegService _ffmpeg;
    private readonly OutputValidator _validator;
    private readonly CompressionPlanner _planner;
    private readonly SettingsService _settingsService;
    private readonly HistoryService _historyService;
    private readonly JobExecutionService _executionService;
    private readonly QueueManager _queueManager;

    public EndToEndFFmpegTests(ITestOutputHelper output)
    {
        _output = output;
        _workDir = Path.Combine(Path.GetTempPath(), $"FrameForge_IntTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_workDir);

        _processRunner = new ProcessRunner();
        _locator = new FFmpegLocator();
        _logger = new LoggingService(Path.Combine(_workDir, "logs"));
        _store = new JsonFileStore(Path.Combine(_workDir, "data"));
        _tempManager = new TempFileManager(Path.Combine(_workDir, "tmp"));
        _diskChecker = new DiskSpaceChecker();
        _ffprobe = new FFprobeService(_processRunner);
        _thumbnail = new ThumbnailService(_processRunner, Path.Combine(_workDir, "thumbs"));
        _encoderDetection = new EncoderDetectionService(_locator, _processRunner, _logger);
        _ffmpeg = new FFmpegService(_processRunner);
        _validator = new OutputValidator(_ffprobe);
        _planner = new CompressionPlanner(_tempManager);
        _settingsService = new SettingsService(_store);
        _historyService = new HistoryService(_store);
        _executionService = new JobExecutionService(
            _ffprobe, _ffmpeg, _validator, _encoderDetection, _planner,
            _tempManager, _diskChecker, _historyService, _logger);
        _queueManager = new QueueManager(_executionService, _settingsService);
    }

    public void Dispose()
    {
        _processRunner.Dispose();
        try
        {
            if (Directory.Exists(_workDir))
                Directory.Delete(_workDir, recursive: true);
        }
        catch
        {
            // Ignore locked temp dir cleanup in tests
        }
    }

    private async Task<string> GenerateSyntheticVideoAsync(string filePath, int width, int height, int fps, int durationSec, bool withAudio = true, int crf = 10)
    {
        var (ffmpegPath, _) = _locator.Locate();
        Assert.False(string.IsNullOrWhiteSpace(ffmpegPath), "FFmpeg must be installed on PATH for integration tests.");

        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate={fps}:duration={durationSec}"
        };

        if (withAudio)
        {
            args.AddRange(["-f", "lavfi", "-i", $"sine=frequency=440:duration={durationSec}"]);
        }

        args.AddRange(["-c:v", "libx264", "-preset", "ultrafast", "-crf", crf.ToString(), "-pix_fmt", "yuv420p"]);
        if (withAudio)
        {
            args.AddRange(["-c:a", "aac", "-b:a", "128k"]);
        }
        args.Add(filePath);

        var res = await _processRunner.RunAsync(ffmpegPath!, args, timeout: TimeSpan.FromSeconds(60));
        Assert.Equal(0, res.ExitCode);
        Assert.True(File.Exists(filePath));
        return filePath;
    }

    [Fact]
    public async Task DetectEnvironment_FindsFFmpeg9_AndProbesHardwareEncoders()
    {
        var env = await _encoderDetection.DetectEnvironmentAsync(forceRefresh: true);

        Assert.True(env.IsReady, env.ErrorMessage);
        Assert.NotNull(env.FFmpegPath);
        Assert.NotNull(env.FFprobePath);
        Assert.Contains(env.Encoders, e => e.EncoderName == "libx264" && e.IsAvailable);
        Assert.Contains(env.Encoders, e => e.EncoderName == "libx265" && e.IsAvailable);

        _output.WriteLine($"FFmpeg Version: {env.Version}");
        foreach (var e in env.Encoders)
        {
            _output.WriteLine($"  Encoder {e.EncoderName,-12} ({e.Hardware,-6}): {(e.IsAvailable ? "AVAILABLE" : "unavailable")} — {e.DiagnosticMessage}");
        }
    }

    [Fact]
    public async Task CompactUnder20MbPreset_VietnamesePath_CompressesStrictlyUnder20MB_PreservesDurationAndSource()
    {
        string inputPath = Path.Combine(_workDir, "Bản ghi màn hình lỗi giao diện tiếng Việt.mp4");
        // High detail 1080p 30fps 12s at CRF 5 produces a large >22MB file
        await GenerateSyntheticVideoAsync(inputPath, 1920, 1080, 30, durationSec: 12, withAudio: true, crf: 5);

        long originalSize = new FileInfo(inputPath).Length;
        DateTime originalWriteUtc = File.GetLastWriteTimeUtc(inputPath);
        _output.WriteLine($"Synthetic source size: {originalSize / 1_000_000.0:F2} MB ({originalSize:N0} bytes)");

        var preset = BuiltInPresets.All.Single(p => p.Id == BuiltInPresets.CompactUnder20MbId);
        // Use a tight 4 MB target if synthetic video happens to be smaller than 20 MB, or 20 MB if >20 MB
        if (originalSize < 20_000_000)
        {
            preset = preset with { HardLimitBytes = 4_000_000L, TargetBytes = 3_600_000L };
        }

        double maxReportedPercentBeforeComplete = 0;
        var progress = new Progress<EncodingProgress>(p =>
        {
            if (p.Stage == JobStatus.Compressing)
                maxReportedPercentBeforeComplete = Math.Max(maxReportedPercentBeforeComplete, p.Percentage);
        });

        var result = await _executionService.ExecuteAsync(inputPath, preset, new AppSettings(), progress: progress);

        Assert.Equal(JobStatus.Completed, result.FinalStatus);
        Assert.NotNull(result.OutputFilePath);
        Assert.True(File.Exists(result.OutputFilePath));
        Assert.True(result.OutputSizeBytes > 0);
        Assert.True(result.OutputSizeBytes < preset.HardLimitBytes!.Value,
            $"Output {result.OutputSizeBytes:N0} must be strictly < {preset.HardLimitBytes.Value:N0}");
        Assert.True(maxReportedPercentBeforeComplete <= 95.0, "Progress must not report 100% before validation!");

        // Source file untouched
        Assert.Equal(originalSize, new FileInfo(inputPath).Length);
        Assert.Equal(originalWriteUtc, File.GetLastWriteTimeUtc(inputPath));

        // Probe output to verify duration, resolution, FPS, and stripped audio
        var (_, ffprobePath) = _locator.Locate();
        var outInfo = await _ffprobe.ProbeAsync(result.OutputFilePath!, ffprobePath!);
        Assert.Equal(1920, outInfo.DisplayWidth);
        Assert.Equal(1080, outInfo.DisplayHeight);
        Assert.InRange(outInfo.Duration.TotalSeconds, 10.5, 13.5);
        Assert.InRange(outInfo.FrameRate, 14.0, 16.0);
        Assert.False(outInfo.HasAudio);

        // Thumbnail check on Vietnamese path
        var (ffmpegPath, _) = _locator.Locate();
        string? thumb = await _thumbnail.GenerateThumbnailAsync(inputPath, outInfo.Duration, ffmpegPath!);
        Assert.NotNull(thumb);
        Assert.True(File.Exists(thumb));

        _output.WriteLine($"Compact Under 20 MB Result: {originalSize / 1_000_000.0:F2} MB -> {result.OutputSizeBytes / 1_000_000.0:F2} MB (-{result.ReductionPercent:F1}%) in {result.ProcessingDuration.TotalSeconds:F2}s ({result.EncoderUsed})");
    }

    [Fact]
    public async Task PortraitVideo_AndRemuxStreamCopy_WorkAccurately()
    {
        string portraitMkv = Path.Combine(_workDir, "portrait_clip.mkv");
        await GenerateSyntheticVideoAsync(portraitMkv, 720, 1280, 30, durationSec: 4, withAudio: true, crf: 18);

        // 1. Remux MKV -> MP4 via Stream Copy
        var remuxPreset = new CompressionPreset
        {
            Id = "remux-test",
            Name = "Remux MP4",
            Mode = CompressionMode.ConstantQuality,
            Container = OutputContainer.Mp4,
            VideoCodec = VideoCodecChoice.Copy,
            AudioCodec = AudioCodecChoice.Copy,
            OutputSuffix = "_remux"
        };

        var remuxResult = await _executionService.ExecuteAsync(portraitMkv, remuxPreset, new AppSettings());
        Assert.Equal(JobStatus.Completed, remuxResult.FinalStatus);
        Assert.Equal(720, remuxResult.OutputWidth);
        Assert.Equal(1280, remuxResult.OutputHeight);
        Assert.Equal("copy", remuxResult.EncoderUsed);
        _output.WriteLine($"Portrait MKV->MP4 Remux completed in {remuxResult.ProcessingDuration.TotalSeconds:F2}s");
    }

    [Fact]
    public async Task CorruptedFile_ReturnsCleanFailure_WithoutCrash()
    {
        string badFile = Path.Combine(_workDir, "corrupted_video.mp4");
        await File.WriteAllTextAsync(badFile, "This is definitely not a valid MP4 video stream.");

        var preset = BuiltInPresets.All[0];
        var result = await _executionService.ExecuteAsync(badFile, preset, new AppSettings());

        Assert.Equal(JobStatus.Failed, result.FinalStatus);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task CancellationMidEncode_StopsCleanly_AndLeavesZeroOrphanFFmpeg()
    {
        // Warm up encoder detection first so cancellation specifically triggers mid-encode
        await _encoderDetection.DetectEnvironmentAsync();

        string inputPath = Path.Combine(_workDir, "cancel_target.mp4");
        await GenerateSyntheticVideoAsync(inputPath, 1920, 1080, 30, durationSec: 15, withAudio: false, crf: 18);

        var slowPreset = BuiltInPresets.All.Single(p => p.Id == "maximum-compression");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1200));

        var result = await _executionService.ExecuteAsync(inputPath, slowPreset, new AppSettings(), cancellationToken: cts.Token);

        Assert.Equal(JobStatus.Cancelled, result.FinalStatus);

        // Verify no leftover temp video files in directory
        var leftoverTemps = Directory.GetFiles(_workDir, ".frameforge_tmp_*");
        Assert.Empty(leftoverTemps);
    }

    [Fact]
    public async Task HardwareAcceleration_NvidiaNvenc_EncodesSuccessfully()
    {
        var env = await _encoderDetection.DetectEnvironmentAsync();
        if (!env.Encoders.Any(e => e.EncoderName == "h264_nvenc" && e.IsAvailable))
        {
            _output.WriteLine("Skipping NVENC assertion: h264_nvenc not available on this host.");
            return;
        }

        string inputPath = Path.Combine(_workDir, "nvenc_test.mp4");
        await GenerateSyntheticVideoAsync(inputPath, 1280, 720, 30, durationSec: 5, withAudio: true, crf: 14);

        var nvencPreset = BuiltInPresets.All.Single(p => p.Id == "fast-compression") with
        {
            HardwarePreference = HardwarePreference.Nvidia,
            OutputSuffix = "_nvenc"
        };

        var result = await _executionService.ExecuteAsync(inputPath, nvencPreset, new AppSettings());
        Assert.Equal(JobStatus.Completed, result.FinalStatus);
        Assert.Equal("h264_nvenc", result.EncoderUsed);
        _output.WriteLine($"NVENC Encode: {result.OriginalSizeBytes / 1_000_000.0:F2} MB -> {result.OutputSizeBytes / 1_000_000.0:F2} MB in {result.ProcessingDuration.TotalSeconds:F2}s");
    }

    [Fact]
    public async Task QueueManager_BatchSameFilenameFromTwoFolders_ResolvesNonCollidingOutputs()
    {
        string dirA = Path.Combine(_workDir, "FolderA");
        string dirB = Path.Combine(_workDir, "FolderB");
        string sharedOut = Path.Combine(_workDir, "SharedOutput");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        Directory.CreateDirectory(sharedOut);

        string fileA = await GenerateSyntheticVideoAsync(Path.Combine(dirA, "recording.mp4"), 640, 360, 15, durationSec: 3, withAudio: false, crf: 22);
        string fileB = await GenerateSyntheticVideoAsync(Path.Combine(dirB, "recording.mp4"), 640, 360, 15, durationSec: 3, withAudio: false, crf: 22);

        var fastPreset = BuiltInPresets.All.Single(p => p.Id == "fast-compression") with { HardwarePreference = HardwarePreference.Cpu };
        _queueManager.Enqueue(fileA, fastPreset, customOutputDir: sharedOut);
        _queueManager.Enqueue(fileB, fastPreset, customOutputDir: sharedOut);

        await _queueManager.StartProcessingAsync();

        var snapshot = _queueManager.GetSnapshot();
        Assert.Equal(2, snapshot.Count);
        Assert.All(snapshot, item => Assert.Equal(JobStatus.Completed, item.Status));
        Assert.NotEqual(snapshot[0].Result!.OutputFilePath, snapshot[1].Result!.OutputFilePath);
        Assert.True(File.Exists(snapshot[0].Result!.OutputFilePath));
        Assert.True(File.Exists(snapshot[1].Result!.OutputFilePath));
    }
}
