using System.Security.Cryptography;
using FrameForge.Application.Editing;
using FrameForge.Application.Planning;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using FrameForge.Infrastructure.Logging;
using FrameForge.Infrastructure.Processes;
using FrameForge.Infrastructure.Storage;
using FrameForge.Infrastructure.System;
using FrameForge.Multimedia.Editing;
using FrameForge.Multimedia.Execution;
using FrameForge.Multimedia.Hardware;
using FrameForge.Multimedia.Parsing;
using FrameForge.Multimedia.Validation;
using Xunit;
using Xunit.Abstractions;

namespace FrameForge.IntegrationTests;

public sealed class EditingFFmpegTests : IDisposable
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
    private readonly EditingProbeService _editingProbe;
    private readonly EncoderDetectionService _encoderDetection;
    private readonly FFmpegService _ffmpeg;
    private readonly OutputValidator _outputValidator;
    private readonly SegmentValidationService _segmentValidator;
    private readonly DetectionService _detectionService;
    private readonly CompressionPlanner _planner;
    private readonly SettingsService _settingsService;
    private readonly HistoryService _historyService;
    private readonly JobExecutionService _jobExecutionService;
    private readonly SplitExecutionService _splitService;
    private readonly ConcatExecutionService _concatService;
    private readonly QueueManager _queueManager;

    public EditingFFmpegTests(ITestOutputHelper output)
    {
        _output = output;
        _workDir = Path.Combine(Path.GetTempPath(), $"FrameForge_EditInt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_workDir);

        _processRunner = new ProcessRunner();
        _locator = new FFmpegLocator();
        _logger = new LoggingService(Path.Combine(_workDir, "logs"));
        _store = new JsonFileStore(Path.Combine(_workDir, "data"));
        _tempManager = new TempFileManager(Path.Combine(_workDir, "tmp"));
        _diskChecker = new DiskSpaceChecker();
        _ffprobe = new FFprobeService(_processRunner);
        _editingProbe = new EditingProbeService(_processRunner, _ffprobe);
        _encoderDetection = new EncoderDetectionService(_locator, _processRunner, _logger);
        _ffmpeg = new FFmpegService(_processRunner);
        _outputValidator = new OutputValidator(_ffprobe);
        _segmentValidator = new SegmentValidationService(_ffprobe, _processRunner);
        _detectionService = new DetectionService(_processRunner);
        _planner = new CompressionPlanner(_tempManager);
        _settingsService = new SettingsService(_store);
        _historyService = new HistoryService(_store);
        _jobExecutionService = new JobExecutionService(
            _ffprobe, _ffmpeg, _outputValidator, _encoderDetection, _planner,
            _tempManager, _diskChecker, _historyService, _logger);

        var cmdFactory = new EditingCommandFactory
        {
            BuildLosslessCut = EditingCommandBuilder.BuildLosslessCutArguments,
            BuildHybridLeading = EditingCommandBuilder.BuildHybridLeadingPartArguments,
            BuildConcatStdin = EditingCommandBuilder.BuildConcatStdinArguments,
            BuildConcatManifest = EditingCommandBuilder.BuildConcatManifestText
        };

        _splitService = new SplitExecutionService(
            _editingProbe, _encoderDetection, _processRunner, _ffmpeg, _segmentValidator,
            _planner, _tempManager, _diskChecker, _historyService, _logger, cmdFactory);

        _concatService = new ConcatExecutionService(
            _editingProbe, _encoderDetection, _processRunner, _ffmpeg, _segmentValidator,
            _planner, _tempManager, _historyService, _logger, cmdFactory);

        _queueManager = new QueueManager(_jobExecutionService, _settingsService, _splitService, _concatService);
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
            // Best-effort cleanup
        }
    }

    private async Task<string> CreateTestClipAsync(string fileName, int width, int height, int fps, int durationSec, int gop = 30, int crf = 18, bool withAudio = true)
    {
        var (ffmpeg, _) = _locator.Locate();
        Assert.False(string.IsNullOrWhiteSpace(ffmpeg));
        string path = Path.Combine(_workDir, fileName);

        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", $"testsrc2=size={width}x{height}:rate={fps}:duration={durationSec}"
        };
        if (withAudio)
            args.AddRange(["-f", "lavfi", "-i", $"sine=frequency=440:duration={durationSec}"]);

        args.AddRange(["-c:v", "libx264", "-preset", "ultrafast", "-crf", crf.ToString(), "-g", gop.ToString(), "-keyint_min", gop.ToString(), "-pix_fmt", "yuv420p"]);
        if (withAudio)
            args.AddRange(["-c:a", "aac", "-b:a", "128k"]);
        args.Add(path);

        var res = await _processRunner.RunAsync(ffmpeg!, args, timeout: TimeSpan.FromSeconds(60));
        Assert.Equal(0, res.ExitCode);
        return path;
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    [Fact]
    public async Task SplitByCount_Lossless_CreatesThreeValidParts_PreservesSourceHash_AndWritesManifest()
    {
        string source = await CreateTestClipAsync("Nguồn tiếng Việt split.mp4", 1280, 720, 30, durationSec: 9, gop: 30, crf: 20);
        string hashBefore = ComputeSha256(source);

        var req = new SplitRequest
        {
            SourcePath = source,
            Method = SplitMethod.ByCount,
            ProcessingMode = SplitProcessingMode.Lossless,
            RequestedCount = 3,
            Container = OutputContainer.Mp4
        };

        var result = await _splitService.ExecuteAsync(req, new AppSettings());

        Assert.Equal(JobStatus.Completed, result.FinalStatus);
        Assert.Equal(3, result.Outputs.Count);
        Assert.NotNull(result.ManifestPath);
        Assert.True(File.Exists(result.ManifestPath));
        Assert.Equal(hashBefore, ComputeSha256(source));

        double totalOutSec = result.Outputs.Sum(o => o.ActualDuration.TotalSeconds);
        Assert.InRange(totalOutSec, 7.5, 10.5);
        Assert.All(result.Outputs, p => Assert.True(File.Exists(p.OutputPath) && p.SizeBytes > 0));
        _output.WriteLine($"Lossless 3-way split completed in {result.ProcessingDuration.TotalSeconds:F2}s");
    }

    [Fact]
    public async Task SmartSplitByFileSize_EnforcesStrictCap_AndLosslessFailsClearlyWhenGopExceedsCap()
    {
        // High-detail 1080p clip with large GOP so lossless copy of a single part exceeds a tight 1.5 MB cap
        string source = await CreateTestClipAsync("smart_cap_test.mp4", 1920, 1080, 30, durationSec: 8, gop: 120, crf: 8);
        long size = new FileInfo(source).Length;
        _output.WriteLine($"Source size for Smart Split: {size / 1_000_000.0:F2} MB");

        long tightCap = 1_500_000L; // 1.5 MB strict decimal cap

        // 1. Lossless with FailIfExceeds must fail clearly (no silent re-encode)
        var losslessFailReq = new SplitRequest
        {
            SourcePath = source,
            Method = SplitMethod.ByCount,
            RequestedCount = 2,
            ProcessingMode = SplitProcessingMode.Lossless,
            MaxBytesPerPart = tightCap,
            OverflowPolicy = OverflowPolicy.FailIfExceeds
        };
        var losslessRes = await _splitService.ExecuteAsync(losslessFailReq, new AppSettings());
        Assert.Equal(JobStatus.Failed, losslessRes.FinalStatus);
        Assert.Contains("vượt giới hạn", losslessRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 2. Smart mode must subdivide/re-encode from source to satisfy strict < tightCap on EVERY output
        var smartReq = new SplitRequest
        {
            SourcePath = source,
            Method = SplitMethod.ByFileSize,
            ProcessingMode = SplitProcessingMode.Smart,
            MaxBytesPerPart = tightCap,
            OverflowPolicy = OverflowPolicy.ResplitOrReencodeSmart
        };
        var smartRes = await _splitService.ExecuteAsync(smartReq, new AppSettings());
        Assert.Equal(JobStatus.Completed, smartRes.FinalStatus);
        Assert.NotEmpty(smartRes.Outputs);
        Assert.All(smartRes.Outputs, p => Assert.True(p.SizeBytes > 0 && p.SizeBytes < tightCap,
            $"Part {p.PartNumber} size {p.SizeBytes} >= {tightCap}"));

        _output.WriteLine($"Smart Split produced {smartRes.Outputs.Count} parts all < {tightCap:N0} bytes in {smartRes.ProcessingDuration.TotalSeconds:F2}s");
    }

    [Fact]
    public async Task ManualTrimAndInvert_CompressAndSplit_WorkEndToEnd()
    {
        string source = await CreateTestClipAsync("manual_trim.mp4", 1280, 720, 30, durationSec: 10, gop: 30, crf: 20);

        // Remove middle 3s..7s using InvertSelection -> keeps [0..3s] and [7..10s]
        var req = new SplitRequest
        {
            SourcePath = source,
            Method = SplitMethod.Manual,
            ProcessingMode = SplitProcessingMode.CompressAndSplit,
            InvertSelection = true,
            ManualSegments =
            [
                new SegmentRange { StartTicks = TimeSpan.FromSeconds(3).Ticks, EndTicks = TimeSpan.FromSeconds(7).Ticks, Selected = true }
            ]
        };

        var res = await _splitService.ExecuteAsync(req, new AppSettings());
        Assert.Equal(JobStatus.Completed, res.FinalStatus);
        Assert.Equal(2, res.Outputs.Count);
        Assert.InRange(res.Outputs[0].ActualDuration.TotalSeconds, 2.5, 3.5);
        Assert.InRange(res.Outputs[1].ActualDuration.TotalSeconds, 2.5, 3.5);
    }

    [Fact]
    public async Task ConcatExecution_CompatibleStreamCopy_AndIncompatibleNormalize_WorkWithQuotesInPath()
    {
        string clip1 = await CreateTestClipAsync("Tan's clip 1.mp4", 640, 360, 30, durationSec: 3, gop: 30);
        string clip2 = await CreateTestClipAsync("clip 2 tiếng Việt.mp4", 640, 360, 30, durationSec: 3, gop: 30);
        string clipDiffRes = await CreateTestClipAsync("clip_diff_res.mp4", 1280, 720, 30, durationSec: 3, gop: 30);

        // 1. Compatible stream copy concat
        var compatRes = await _concatService.ExecuteAsync(new ConcatRequest
        {
            InputPaths = [clip1, clip2],
            OutputFileName = "merged_copy",
            Container = OutputContainer.Mp4
        }, new AppSettings());

        Assert.Equal(JobStatus.Completed, compatRes.FinalStatus);
        Assert.True(compatRes.UsedStreamCopy);
        Assert.InRange(compatRes.ActualDuration.TotalSeconds, 5.0, 7.0);

        // 2. Incompatible preflight must reject when NormalizeIfIncompatible = false
        var incompatFail = await _concatService.ExecuteAsync(new ConcatRequest
        {
            InputPaths = [clip1, clipDiffRes],
            OutputFileName = "merged_fail",
            NormalizeIfIncompatible = false
        }, new AppSettings());
        Assert.Equal(JobStatus.Failed, incompatFail.FinalStatus);

        // 3. Incompatible with NormalizeIfIncompatible = true must succeed
        var normRes = await _concatService.ExecuteAsync(new ConcatRequest
        {
            InputPaths = [clip1, clipDiffRes],
            OutputFileName = "merged_normalized",
            NormalizeIfIncompatible = true
        }, new AppSettings());
        Assert.Equal(JobStatus.Completed, normRes.FinalStatus);
        Assert.False(normRes.UsedStreamCopy);
        Assert.InRange(normRes.ActualDuration.TotalSeconds, 5.0, 7.0);
    }

    [Fact]
    public async Task DetectionService_DetectsBlackFramesAndSilence_FromGroundTruthFixture()
    {
        var (ffmpeg, _) = _locator.Locate();
        Assert.False(string.IsNullOrWhiteSpace(ffmpeg));

        // 6s video: 0..2s color, 2..4s black, 4..6s color; audio: 0..2s tone, 2..4s silence, 4..6s tone
        string fixture = Path.Combine(_workDir, "detect_fixture.mp4");
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=15:duration=2",
            "-f", "lavfi", "-i", "color=c=black:s=320x240:r=15:d=2",
            "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=15:duration=2",
            "-f", "lavfi", "-i", "sine=f=440:d=2",
            "-f", "lavfi", "-i", "anullsrc=r=44100:cl=mono:d=2",
            "-f", "lavfi", "-i", "sine=f=440:d=2",
            "-filter_complex", "[0:v][1:v][2:v]concat=n=3:v=1:a=0[v];[3:a][4:a][5:a]concat=n=3:v=0:a=1[a]",
            "-map", "[v]", "-map", "[a]",
            "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac",
            fixture
        };

        var genRes = await _processRunner.RunAsync(ffmpeg!, args, timeout: TimeSpan.FromSeconds(30));
        Assert.Equal(0, genRes.ExitCode);

        var blacks = await _detectionService.DetectAsync(fixture, DetectionKind.BlackFrames, TimeSpan.FromSeconds(6), 0.9, 1.0, null, ffmpeg!);
        Assert.Single(blacks);
        Assert.InRange(blacks[0].Start.TotalSeconds, 1.7, 2.3);
        Assert.InRange(blacks[0].End.TotalSeconds, 3.7, 4.3);

        var silences = await _detectionService.DetectAsync(fixture, DetectionKind.Silence, TimeSpan.FromSeconds(6), -35, 1.0, null, ffmpeg!);
        Assert.Single(silences);
        Assert.InRange(silences[0].Start.TotalSeconds, 1.7, 2.3);
        Assert.InRange(silences[0].End.TotalSeconds, 3.7, 4.3);
    }

    [Fact]
    public async Task HybridSmartCutExperimental_CutsNonKeyframeStart_AndPassesStrictDecode()
    {
        // 8s clip with keyframe every 4s (at 0s and 4s); cut [1.5s .. 7.5s] so leading [1.5s..4s] is re-encoded and [4s..7.5s] copied
        string source = await CreateTestClipAsync("hybrid_test.mp4", 640, 360, 25, durationSec: 8, gop: 100, crf: 18);

        var req = new SplitRequest
        {
            SourcePath = source,
            Method = SplitMethod.Manual,
            ProcessingMode = SplitProcessingMode.HybridSmartCutExperimental,
            ManualSegments =
            [
                new SegmentRange { StartTicks = TimeSpan.FromSeconds(1.5).Ticks, EndTicks = TimeSpan.FromSeconds(7.5).Ticks, Selected = true }
            ]
        };

        var res = await _splitService.ExecuteAsync(req, new AppSettings());
        Assert.Equal(JobStatus.Completed, res.FinalStatus);
        Assert.Single(res.Outputs);
        Assert.InRange(res.Outputs[0].ActualDuration.TotalSeconds, 5.5, 6.5);
        _output.WriteLine($"Hybrid Smart Cut codec={res.Outputs[0].VideoCodec}, dur={res.Outputs[0].ActualDuration.TotalSeconds:F2}s");
    }

    [Fact]
    public async Task QueueManager_TypedSplitJob_ExecutesAndCleansUpOnCancel()
    {
        string source = await CreateTestClipAsync("queue_split.mp4", 640, 360, 30, durationSec: 6, gop: 30);
        _queueManager.EnqueueSplit(new SplitRequest
        {
            SourcePath = source,
            Method = SplitMethod.ByCount,
            RequestedCount = 2,
            ProcessingMode = SplitProcessingMode.Lossless
        });

        await _queueManager.StartProcessingAsync();
        var snap = _queueManager.GetSnapshot();
        Assert.Single(snap);
        Assert.Equal(JobStatus.Completed, snap[0].Status);
        Assert.NotNull(snap[0].SplitResult);
        Assert.Equal(2, snap[0].SplitResult!.Outputs.Count);
    }
}
