using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Planning;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Editing;

public delegate IReadOnlyList<string> BuildLosslessCutArgsDelegate(
    string inputPath,
    string tempOutputPath,
    OutputContainer container,
    TimeSpan cutFrom,
    TimeSpan cutTo,
    TimeSpan totalDuration,
    DetailedMediaInfo detailedInfo,
    IReadOnlyList<int> selectedStreamIndices);

public delegate IReadOnlyList<string> BuildHybridLeadingArgsDelegate(
    string inputPath,
    string tempPartPath,
    OutputContainer container,
    double cutFromSeconds,
    double cutToSeconds,
    string videoEncoder,
    long videoBitrateBps,
    int hasBFrames,
    IReadOnlyList<int> selectedStreamIndices,
    int videoStreamIndex);

public delegate IReadOnlyList<string> BuildConcatStdinArgsDelegate(
    string tempOutputPath,
    OutputContainer container,
    string? metadataSourcePath,
    IReadOnlyList<int>? selectedStreamIndices);

public delegate string BuildConcatManifestDelegate(IReadOnlyList<string> localFilePaths);

public sealed class EditingCommandFactory
{
    public required BuildLosslessCutArgsDelegate BuildLosslessCut { get; init; }
    public required BuildHybridLeadingArgsDelegate BuildHybridLeading { get; init; }
    public required BuildConcatStdinArgsDelegate BuildConcatStdin { get; init; }
    public required BuildConcatManifestDelegate BuildConcatManifest { get; init; }
}

public sealed class SplitExecutionService
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IEditingProbeService _probeService;
    private readonly IEncoderDetectionService _encoderDetection;
    private readonly IProcessRunner _processRunner;
    private readonly IFFmpegService _ffmpegService;
    private readonly ISegmentValidationService _validator;
    private readonly CompressionPlanner _compressionPlanner;
    private readonly ITempFileManager _tempFileManager;
    private readonly IDiskSpaceChecker _diskSpaceChecker;
    private readonly HistoryService _historyService;
    private readonly ILoggingService _logger;
    private readonly EditingCommandFactory _commandFactory;

    public SplitExecutionService(
        IEditingProbeService probeService,
        IEncoderDetectionService encoderDetection,
        IProcessRunner processRunner,
        IFFmpegService ffmpegService,
        ISegmentValidationService validator,
        CompressionPlanner compressionPlanner,
        ITempFileManager tempFileManager,
        IDiskSpaceChecker diskSpaceChecker,
        HistoryService historyService,
        ILoggingService logger,
        EditingCommandFactory commandFactory)
    {
        _probeService = probeService;
        _encoderDetection = encoderDetection;
        _processRunner = processRunner;
        _ffmpegService = ffmpegService;
        _validator = validator;
        _compressionPlanner = compressionPlanner;
        _tempFileManager = tempFileManager;
        _diskSpaceChecker = diskSpaceChecker;
        _historyService = historyService;
        _logger = logger;
        _commandFactory = commandFactory;
    }

    public async Task<(DetailedMediaInfo Details, KeyframeIndex? Keyframes, IReadOnlyList<SegmentPlan> Plans)> BuildPreviewPlanAsync(
        SplitRequest request,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        var env = await _encoderDetection.DetectEnvironmentAsync(settings.CustomFFmpegDirectory, false, cancellationToken).ConfigureAwait(false);
        if (!env.IsReady || string.IsNullOrWhiteSpace(env.FFprobePath))
            throw new InvalidOperationException(env.ErrorMessage ?? "FFprobe chưa sẵn sàng.");

        var details = await _probeService.ProbeDetailedAsync(request.SourcePath, env.FFprobePath, cancellationToken).ConfigureAwait(false);
        var selectedStreams = ResolveSelectedStreams(details, request);

        KeyframeIndex? keyframeIndex = null;
        if (request.ProcessingMode is SplitProcessingMode.Lossless or SplitProcessingMode.Smart or SplitProcessingMode.HybridSmartCutExperimental)
        {
            var videoStream = details.Streams.FirstOrDefault(s => s.CodecType == "video" && !s.IsAttachedPic);
            if (videoStream is not null)
            {
                keyframeIndex = await _probeService.ProbeKeyframesAsync(request.SourcePath, videoStream.Index, env.FFprobePath, cancellationToken).ConfigureAwait(false);
            }
        }

        var rawSegments = BuildRequestedSegments(request, details, keyframeIndex);
        var plans = SegmentPlanner.AlignToSharedKeyframes(
            rawSegments,
            keyframeIndex,
            details.BaseInfo.Duration,
            details.BaseInfo.FileSizeBytes,
            selectedStreams,
            request.ProcessingMode);

        return (details, keyframeIndex, plans);
    }

    public async Task<SplitJobResult> ExecuteAsync(
        SplitRequest request,
        AppSettings settings,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var warnings = new List<string>();
        string? stagingDir = null;

        try
        {
            var env = await _encoderDetection.DetectEnvironmentAsync(settings.CustomFFmpegDirectory, false, cancellationToken).ConfigureAwait(false);
            if (!env.IsReady || string.IsNullOrWhiteSpace(env.FFmpegPath) || string.IsNullOrWhiteSpace(env.FFprobePath))
            {
                return new SplitJobResult
                {
                    FinalStatus = JobStatus.Failed,
                    ProcessingDuration = sw.Elapsed,
                    ErrorMessage = env.ErrorMessage ?? "FFmpeg/FFprobe chưa sẵn sàng."
                };
            }

            progress?.Report((5, "Đang phân tích cấu trúc & keyframe video..."));
            var (details, keyframeIndex, initialPlans) = await BuildPreviewPlanAsync(request, settings, cancellationToken).ConfigureAwait(false);

            if (initialPlans.Count == 0)
            {
                return new SplitJobResult
                {
                    FinalStatus = JobStatus.Failed,
                    OriginalSizeBytes = details.BaseInfo.FileSizeBytes,
                    ProcessingDuration = sw.Elapsed,
                    ErrorMessage = "Không có đoạn cắt hợp lệ nào để xuất."
                };
            }

            string outputDir = !string.IsNullOrWhiteSpace(request.OutputDirectory)
                ? request.OutputDirectory
                : (settings.UseSourceDirectoryForOutput
                    ? (Path.GetDirectoryName(request.SourcePath) ?? Environment.CurrentDirectory)
                    : (settings.CustomOutputDirectory ?? Path.GetDirectoryName(request.SourcePath) ?? Environment.CurrentDirectory));
            Directory.CreateDirectory(outputDir);

            if (!_diskSpaceChecker.HasSufficientSpace(outputDir, details.BaseInfo.FileSizeBytes, out long availBytes))
            {
                return new SplitJobResult
                {
                    FinalStatus = JobStatus.Failed,
                    OriginalSizeBytes = details.BaseInfo.FileSizeBytes,
                    ProcessingDuration = sw.Elapsed,
                    ErrorMessage = $"Không đủ dung lượng ổ đĩa tại '{outputDir}'. Còn trống {availBytes / 1_000_000.0:F1} MB."
                };
            }

            stagingDir = Path.Combine(outputDir, $".frameforge_split_{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDir);

            string ext = CompatibilityChecker.GetFileExtension(request.Container);
            var stagedResults = new List<(string StagedPath, SegmentResult Metadata)>();
            long? hardLimit = request.Method == SplitMethod.ByFileSize || request.MaxBytesPerPart.HasValue
                ? request.MaxBytesPerPart
                : null;

            int totalInitial = initialPlans.Count;
            for (int i = 0; i < totalInitial; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var plan = initialPlans[i];
                double basePct = 10 + (80.0 * i / totalInitial);
                progress?.Report((basePct, $"Đang xử lý đoạn {i + 1}/{totalInitial}..."));

                var parts = await ExecuteSinglePlannedSegmentAsync(
                    request,
                    details,
                    keyframeIndex,
                    plan,
                    env,
                    settings,
                    stagingDir,
                    ext,
                    hardLimit,
                    depth: 0,
                    cancellationToken).ConfigureAwait(false);

                stagedResults.AddRange(parts);
            }

            // All parts verified in staging -> publish sequentially with collision-free names
            progress?.Report((94, "Đang hoàn tất và xuất tệp..."));
            string sourceBaseName = Path.GetFileNameWithoutExtension(request.SourcePath);
            var publishedPaths = new List<string>(stagedResults.Count);
            var finalResults = new List<SegmentResult>(stagedResults.Count);

            for (int i = 0; i < stagedResults.Count; i++)
            {
                var (stagedPath, meta) = stagedResults[i];
                string partNumStr = SegmentPlanner.FormatSegmentNumber(i, stagedResults.Count, 4);
                string suffix = $"{request.OutputSuffix}_{partNumStr}";
                string finalPath = _tempFileManager.ResolveOutputPath(
                    request.SourcePath,
                    outputDir,
                    suffix,
                    ext,
                    settings.ConflictPolicy);

                File.Move(stagedPath, finalPath, overwrite: false);
                publishedPaths.Add(finalPath);
                finalResults.Add(meta with { PartNumber = i + 1, OutputPath = finalPath });
                warnings.AddRange(meta.Warnings);
            }

            string manifestPath = _tempFileManager.ResolveOutputPath(
                request.SourcePath,
                outputDir,
                $"{request.OutputSuffix}_manifest",
                ".json",
                ConflictPolicy.AutoRename);

            var manifest = new SplitManifest
            {
                SourcePath = request.SourcePath,
                SourceSizeBytes = details.BaseInfo.FileSizeBytes,
                Method = request.Method,
                RequestedMode = request.ProcessingMode,
                HardCapBytes = hardLimit,
                Parts = finalResults,
                Warnings = warnings.Distinct().ToList()
            };

            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, ManifestJsonOptions), cancellationToken).ConfigureAwait(false);

            await _historyService.AddAsync(new HistoryEntry
            {
                InputFileName = $"{details.BaseInfo.FileName} ({finalResults.Count} phần)",
                InputFilePath = request.SourcePath,
                OutputFilePath = publishedPaths.FirstOrDefault(),
                OutputFilePaths = publishedPaths,
                ManifestFilePath = manifestPath,
                OriginalSizeBytes = details.BaseInfo.FileSizeBytes,
                OutputSizeBytes = finalResults.Sum(r => r.SizeBytes),
                ProcessingDurationSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                PresetName = $"Split ({request.Method} • {request.ProcessingMode})",
                EncoderUsed = string.Join("/", finalResults.Select(r => r.VideoCodec).Distinct()),
                OutputResolution = details.BaseInfo.ResolutionLabel,
                OutputFps = details.BaseInfo.FrameRate,
                Status = JobStatus.Completed
            }, CancellationToken.None).ConfigureAwait(false);

            progress?.Report((100, $"Hoàn thành {finalResults.Count} đoạn!"));

            return new SplitJobResult
            {
                FinalStatus = JobStatus.Completed,
                Outputs = finalResults,
                ManifestPath = manifestPath,
                OriginalSizeBytes = details.BaseInfo.FileSizeBytes,
                ProcessingDuration = sw.Elapsed,
                Warnings = warnings.Distinct().ToList()
            };
        }
        catch (OperationCanceledException)
        {
            return new SplitJobResult
            {
                FinalStatus = JobStatus.Cancelled,
                ProcessingDuration = sw.Elapsed,
                ErrorMessage = "Tác vụ cắt/chia đã bị hủy."
            };
        }
        catch (Exception ex)
        {
            _logger.Error($"SplitExecutionService failed for '{request.SourcePath}'", ex);
            return new SplitJobResult
            {
                FinalStatus = JobStatus.Failed,
                ProcessingDuration = sw.Elapsed,
                ErrorMessage = ex.Message,
                Warnings = warnings
            };
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(stagingDir) && Directory.Exists(stagingDir))
            {
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
            }
        }
    }

    private async Task<List<(string StagedPath, SegmentResult Metadata)>> ExecuteSinglePlannedSegmentAsync(
        SplitRequest request,
        DetailedMediaInfo details,
        KeyframeIndex? keyframeIndex,
        SegmentPlan plan,
        FFmpegEnvironmentStatus env,
        AppSettings settings,
        string stagingDir,
        string ext,
        long? hardLimitBytes,
        int depth,
        CancellationToken cancellationToken)
    {
        var range = plan.PlannedRange;
        string stagedFile = Path.Combine(stagingDir, $"seg_{Guid.NewGuid():N}{ext}");

        // 1. CompressAndSplit or ExactReencode -> go straight to re-encode from original source
        if (request.ProcessingMode is SplitProcessingMode.CompressAndSplit or SplitProcessingMode.ExactReencode)
        {
            var encodedMeta = await ExecuteReencodeSegmentAsync(
                request, details, range, env, settings, stagedFile, hardLimitBytes,
                exactTolerance: request.ProcessingMode == SplitProcessingMode.ExactReencode,
                cancellationToken).ConfigureAwait(false);
            return [(stagedFile, encodedMeta)];
        }

        // 2. Experimental Hybrid Smart Cut (P2)
        if (request.ProcessingMode == SplitProcessingMode.HybridSmartCutExperimental)
        {
            var hybridResult = await TryExecuteHybridSmartCutAsync(
                request, details, keyframeIndex, range, env, stagingDir, stagedFile, ext, hardLimitBytes, cancellationToken).ConfigureAwait(false);
            if (hybridResult is not null)
                return [(stagedFile, hybridResult)];
        }

        // 3. Lossless / Smart copy attempt
        var copyArgs = _commandFactory.BuildLosslessCut(
            request.SourcePath,
            stagedFile,
            request.Container,
            range.Start,
            range.End,
            details.BaseInfo.Duration,
            details,
            plan.SelectedStreamIndices);

        var copyRes = await _processRunner.RunStreamingAsync(env.FFmpegPath!, copyArgs, allowGracefulQuit: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (copyRes.WasCancelled) throw new OperationCanceledException(cancellationToken);

        if (copyRes.ExitCode == 0 && File.Exists(stagedFile))
        {
            var val = await _validator.ValidateSegmentAsync(
                stagedFile,
                range.Duration,
                details.BaseInfo.AspectRatio,
                env.FFprobePath!,
                env.FFmpegPath,
                hardLimitBytes,
                strictDecodeCheck: false,
                exactTolerance: false,
                cancellationToken).ConfigureAwait(false);

            if (val.IsValid)
            {
                return
                [
                    (stagedFile, new SegmentResult
                    {
                        PartNumber = plan.PartNumber,
                        OutputPath = stagedFile,
                        PlannedStart = range.Start,
                        PlannedEnd = range.End,
                        ActualDuration = val.ActualDuration,
                        SizeBytes = val.ActualFileSizeBytes,
                        VideoCodec = details.BaseInfo.VideoCodec,
                        ActualMode = SplitProcessingMode.Lossless,
                        Warnings = plan.Warnings,
                        Status = JobStatus.Completed
                    })
                ];
            }

            _tempFileManager.SafeDeleteFile(stagedFile);

            // Exceeded strict MB cap!
            if (val.ExceedsSizeLimit && hardLimitBytes.HasValue)
            {
                if (request.ProcessingMode == SplitProcessingMode.Lossless && request.OverflowPolicy == OverflowPolicy.FailIfExceeds)
                {
                    throw new InvalidOperationException($"Đoạn {plan.PartNumber} ({val.ActualFileSizeBytes:N0} bytes) vượt giới hạn {hardLimitBytes.Value:N0} bytes ở chế độ Lossless. Hãy chuyển sang chế độ Smart để tự chia nhỏ hoặc nén lại.");
                }

                // Bounded subdivision at internal keyframe first (Smart / ResplitAtKeyframes)
                if (depth < 4 && keyframeIndex is not null && request.OverflowPolicy != OverflowPolicy.FailIfExceeds)
                {
                    long? splitTick = FindInternalKeyframeMidpoint(keyframeIndex, range.StartTicks, range.EndTicks);
                    if (splitTick.HasValue)
                    {
                        var leftRange = range with { EndTicks = splitTick.Value };
                        var rightRange = range with { StartTicks = splitTick.Value };
                        var results = new List<(string, SegmentResult)>();

                        results.AddRange(await ExecuteSinglePlannedSegmentAsync(
                            request, details, keyframeIndex, plan with { PlannedRange = leftRange },
                            env, settings, stagingDir, ext, hardLimitBytes, depth + 1, cancellationToken).ConfigureAwait(false));

                        results.AddRange(await ExecuteSinglePlannedSegmentAsync(
                            request, details, keyframeIndex, plan with { PlannedRange = rightRange },
                            env, settings, stagingDir, ext, hardLimitBytes, depth + 1, cancellationToken).ConfigureAwait(false));

                        return results;
                    }
                }

                // If Smart mode allowed & cannot subdivide further (e.g. single huge GOP) -> re-encode this segment from original source
                if (request.ProcessingMode == SplitProcessingMode.Smart && request.OverflowPolicy == OverflowPolicy.ResplitOrReencodeSmart)
                {
                    var reencoded = await ExecuteReencodeSegmentAsync(
                        request, details, range, env, settings, stagedFile, hardLimitBytes, exactTolerance: false, cancellationToken).ConfigureAwait(false);
                    return
                    [
                        (stagedFile, reencoded with
                        {
                            Warnings = [.. reencoded.Warnings, "GOP quá lớn không thể copy dưới giới hạn; đã tự động nén riêng đoạn này từ nguồn gốc."]
                        })
                    ];
                }

                throw new InvalidOperationException(val.FailureReason ?? "Đoạn đầu ra vượt giới hạn dung lượng.");
            }
        }

        _tempFileManager.SafeDeleteFile(stagedFile);
        if (request.ProcessingMode == SplitProcessingMode.Smart)
        {
            var fallbackMeta = await ExecuteReencodeSegmentAsync(
                request, details, range, env, settings, stagedFile, hardLimitBytes, exactTolerance: false, cancellationToken).ConfigureAwait(false);
            return [(stagedFile, fallbackMeta)];
        }

        throw new InvalidOperationException($"Không thể cắt đoạn {plan.PartNumber}: {copyRes.StandardError}");
    }

    private async Task<SegmentResult> ExecuteReencodeSegmentAsync(
        SplitRequest request,
        DetailedMediaInfo details,
        SegmentRange range,
        FFmpegEnvironmentStatus env,
        AppSettings settings,
        string stagedOutputPath,
        long? hardLimitBytes,
        bool exactTolerance,
        CancellationToken cancellationToken)
    {
        var basePreset = request.CompressionPreset ?? new CompressionPreset
        {
            Id = "split-smart-reencode",
            Name = "Split Encode",
            Mode = hardLimitBytes.HasValue ? CompressionMode.TargetFileSize : CompressionMode.ConstantQuality,
            HardLimitBytes = hardLimitBytes,
            TargetBytes = hardLimitBytes.HasValue ? (long)(hardLimitBytes.Value * 0.94) : null,
            Container = request.Container,
            VideoCodec = VideoCodecChoice.H264,
            EncoderPreset = "medium",
            Crf = 20,
            StripAudio = !details.BaseInfo.HasAudio,
            AudioCodec = request.Container == OutputContainer.WebM ? AudioCodecChoice.Opus : AudioCodecChoice.Aac,
            AudioBitrateKbps = 128,
            HardwarePreference = settings.DefaultHardwarePreference,
            PreferTwoPass = hardLimitBytes.HasValue,
            OptimizeForScreenText = false
        };

        if (hardLimitBytes.HasValue)
        {
            basePreset = basePreset with
            {
                Mode = CompressionMode.TargetFileSize,
                HardLimitBytes = hardLimitBytes,
                TargetBytes = (long)(hardLimitBytes.Value * 0.94),
                PreferTwoPass = true
            };
        }

        // Create a scoped MediaInfo with segment duration so TargetSizeCalculator budgets bits for THIS segment only
        var segmentMedia = details.BaseInfo with
        {
            Duration = range.Duration,
            FileSizeBytes = hardLimitBytes.HasValue ? hardLimitBytes.Value * 2 : details.BaseInfo.FileSizeBytes
        };

        int maxAttempts = hardLimitBytes.HasValue ? Math.Clamp(settings.MaxRetries, 1, 5) : 1;
        long? overrideBitrateBps = null;
        bool forceCpuFallback = false;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var encPlan = _compressionPlanner.CreatePlan(
                segmentMedia,
                basePreset,
                env,
                settings,
                Path.GetDirectoryName(stagedOutputPath),
                overrideBitrateBps,
                attempt,
                forceCpuFallback) with
            {
                InputFilePath = request.SourcePath,
                TempOutputFilePath = stagedOutputPath,
                SourceStart = range.Start,
                SourceDuration = range.Duration
            };

            try
            {
                var res = await _ffmpegService.ExecutePlanAsync(encPlan, range.Duration, env.FFmpegPath!, null, cancellationToken).ConfigureAwait(false);
                _tempFileManager.CleanupPassLogs(encPlan.PassLogPrefix);

                if (res.WasCancelled) throw new OperationCanceledException(cancellationToken);

                if (res.ExitCode != 0)
                {
                    _tempFileManager.SafeDeleteFile(stagedOutputPath);
                    if (encPlan.ResolvedHardware != HardwarePreference.Cpu && !forceCpuFallback)
                    {
                        forceCpuFallback = true;
                        maxAttempts = Math.Max(maxAttempts, attempt + 1);
                        continue;
                    }
                    throw new InvalidOperationException($"FFmpeg re-encode đoạn thất bại (exit {res.ExitCode}): {res.StandardError}");
                }

                var val = await _validator.ValidateSegmentAsync(
                    stagedOutputPath,
                    range.Duration,
                    details.BaseInfo.AspectRatio,
                    env.FFprobePath!,
                    env.FFmpegPath,
                    hardLimitBytes,
                    strictDecodeCheck: false,
                    exactTolerance: exactTolerance,
                    cancellationToken).ConfigureAwait(false);

                if (val.IsValid)
                {
                    return new SegmentResult
                    {
                        OutputPath = stagedOutputPath,
                        PlannedStart = range.Start,
                        PlannedEnd = range.End,
                        ActualDuration = val.ActualDuration,
                        SizeBytes = val.ActualFileSizeBytes,
                        VideoCodec = encPlan.VideoEncoder,
                        ActualMode = request.ProcessingMode,
                        Status = JobStatus.Completed
                    };
                }

                _tempFileManager.SafeDeleteFile(stagedOutputPath);
                if (val.ExceedsSizeLimit && attempt < maxAttempts && encPlan.VideoBitrateBps.HasValue && encPlan.TargetBytes.HasValue)
                {
                    overrideBitrateBps = TargetSizeCalculator.CalculateRetryVideoBitrate(
                        encPlan.VideoBitrateBps.Value,
                        val.ActualFileSizeBytes,
                        encPlan.TargetBytes.Value);
                    if (encPlan.ResolvedHardware != HardwarePreference.Cpu) forceCpuFallback = true;
                    continue;
                }

                throw new InvalidOperationException(val.FailureReason ?? "Đoạn sau khi nén không đạt kiểm tra đầu ra.");
            }
            catch
            {
                _tempFileManager.CleanupPassLogs(encPlan.PassLogPrefix);
                throw;
            }
        }

        throw new InvalidOperationException("Không thể nén đoạn đạt dung lượng mục tiêu sau số lần thử lại tối đa.");
    }

    private async Task<SegmentResult?> TryExecuteHybridSmartCutAsync(
        SplitRequest request,
        DetailedMediaInfo details,
        KeyframeIndex? keyframeIndex,
        SegmentRange range,
        FFmpegEnvironmentStatus env,
        string stagingDir,
        string stagedOutputPath,
        string ext,
        long? hardLimitBytes,
        CancellationToken cancellationToken)
    {
        var videoStreams = details.Streams.Where(s => s.CodecType == "video" && !s.IsAttachedPic).ToList();
        if (videoStreams.Count != 1 || keyframeIndex is null || keyframeIndex.Keyframes.Count == 0)
            return null;

        var vs = videoStreams[0];
        if (range.StartSeconds <= 0.01) return null; // No leading cut needed

        var nextKf = keyframeIndex.Keyframes.FirstOrDefault(k => k.PtsSeconds >= range.StartSeconds);
        if (nextKf is null || Math.Abs(nextKf.PtsSeconds - range.StartSeconds) < 0.02 || nextKf.PtsSeconds >= range.EndSeconds)
            return null;

        string encoder = vs.CodecName.ToLowerInvariant() switch
        {
            "h264" => "libx264",
            "hevc" or "h265" => "libx265",
            "av1" => "libsvtav1",
            _ => string.Empty
        };
        if (string.IsNullOrEmpty(encoder)) return null;

        long bitrateBps = vs.BitrateBps > 0 ? (long)(vs.BitrateBps * 1.2) : (long)(details.BaseInfo.BitrateBps * 1.2);
        string leadPath = Path.Combine(stagingDir, $"hybrid_lead_{Guid.NewGuid():N}{ext}");
        string tailPath = Path.Combine(stagingDir, $"hybrid_tail_{Guid.NewGuid():N}{ext}");

        try
        {
            var selected = ResolveSelectedStreams(details, request);
            var leadArgs = _commandFactory.BuildHybridLeading(
                request.SourcePath, leadPath, request.Container,
                range.StartSeconds, nextKf.PtsSeconds, encoder, bitrateBps, vs.HasBFrames, selected, vs.Index);

            var leadRes = await _processRunner.RunStreamingAsync(env.FFmpegPath!, leadArgs, allowGracefulQuit: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (leadRes.ExitCode != 0 || !File.Exists(leadPath)) return null;

            var tailArgs = _commandFactory.BuildLosslessCut(
                request.SourcePath, tailPath, request.Container,
                TimeSpan.FromSeconds(nextKf.PtsSeconds), range.End, details.BaseInfo.Duration, details, selected);

            var tailRes = await _processRunner.RunStreamingAsync(env.FFmpegPath!, tailArgs, allowGracefulQuit: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (tailRes.ExitCode != 0 || !File.Exists(tailPath)) return null;

            string manifestTxt = _commandFactory.BuildConcatManifest([leadPath, tailPath]);
            var concatArgs = _commandFactory.BuildConcatStdin(stagedOutputPath, request.Container, null, null);
            var concatRes = await _processRunner.RunStreamingAsync(env.FFmpegPath!, concatArgs, standardInputText: manifestTxt, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (concatRes.ExitCode != 0 || !File.Exists(stagedOutputPath)) return null;

            var val = await _validator.ValidateSegmentAsync(
                stagedOutputPath, range.Duration, details.BaseInfo.AspectRatio,
                env.FFprobePath!, env.FFmpegPath, hardLimitBytes,
                strictDecodeCheck: true, exactTolerance: true, cancellationToken).ConfigureAwait(false);

            if (!val.IsValid)
            {
                _tempFileManager.SafeDeleteFile(stagedOutputPath);
                return null;
            }

            return new SegmentResult
            {
                OutputPath = stagedOutputPath,
                PlannedStart = range.Start,
                PlannedEnd = range.End,
                ActualDuration = val.ActualDuration,
                SizeBytes = val.ActualFileSizeBytes,
                VideoCodec = $"{encoder}+copy",
                ActualMode = SplitProcessingMode.HybridSmartCutExperimental,
                Warnings = ["Hybrid Smart Cut (Experimental): đã mã hóa lại GOP đầu và copy phần còn lại."],
                Status = JobStatus.Completed
            };
        }
        finally
        {
            _tempFileManager.SafeDeleteFile(leadPath);
            _tempFileManager.SafeDeleteFile(tailPath);
        }
    }

    private static IReadOnlyList<SegmentRange> BuildRequestedSegments(
        SplitRequest request,
        DetailedMediaInfo details,
        KeyframeIndex? keyframeIndex)
    {
        TimeSpan duration = details.BaseInfo.Duration;
        if (request.Method == SplitMethod.Manual)
        {
            var selected = request.ManualSegments.Where(s => s.Selected && !s.IsMarker && s.EndTicks > s.StartTicks).ToList();
            if (request.InvertSelection)
            {
                return SegmentPlanner.InvertSegments(selected, true, true, duration);
            }
            return SegmentPlanner.SortSegments(selected);
        }

        return request.Method switch
        {
            SplitMethod.ByCount => SegmentPlanner.CreateCountSegments(duration, request.RequestedCount ?? 2, request.MaxSegmentsLimit),
            SplitMethod.ByDuration => SegmentPlanner.CreateFixedDurationSegments(duration, request.RequestedDuration ?? TimeSpan.FromMinutes(1), request.MaxSegmentsLimit),
            SplitMethod.ByFileSize => SegmentPlanner.CreateTargetSizeSegments(duration, details.BaseInfo.FileSizeBytes, request.MaxBytesPerPart ?? 20_000_000L, keyframeIndex, request.MaxSegmentsLimit),
            SplitMethod.ByChapters => details.Chapters.Select((c, idx) => new SegmentRange
            {
                StartTicks = c.Start.Ticks,
                EndTicks = c.End.Ticks,
                Label = string.IsNullOrWhiteSpace(c.Title) ? $"Chapter {idx + 1}" : c.Title
            }).ToList(),
            SplitMethod.ByKeyframes when keyframeIndex is { Keyframes.Count: > 1 } => BuildSegmentsFromKeyframes(keyframeIndex, duration, request.MaxSegmentsLimit),
            _ => SegmentPlanner.SortSegments(request.ManualSegments.Where(s => s.Selected && !s.IsMarker && s.EndTicks > s.StartTicks))
        };
    }

    private static IReadOnlyList<SegmentRange> BuildSegmentsFromKeyframes(KeyframeIndex kfIndex, TimeSpan totalDuration, int maxSegments)
    {
        var list = new List<SegmentRange>();
        for (int i = 0; i < kfIndex.Keyframes.Count && list.Count < maxSegments; i++)
        {
            long start = i == 0 ? 0 : TimeSpan.FromSeconds(kfIndex.Keyframes[i].PtsSeconds).Ticks;
            long end = (i == kfIndex.Keyframes.Count - 1)
                ? totalDuration.Ticks
                : TimeSpan.FromSeconds(kfIndex.Keyframes[i + 1].PtsSeconds).Ticks;

            if (end > start)
            {
                list.Add(new SegmentRange { StartTicks = start, EndTicks = end, Label = $"KF {i + 1}" });
            }
        }
        return list;
    }

    private static IReadOnlyList<int> ResolveSelectedStreams(DetailedMediaInfo details, SplitRequest request)
    {
        if (request.SelectedStreamIndices is { Count: > 0 })
            return request.SelectedStreamIndices;

        if (request.KeepAllCompatibleStreams)
        {
            return details.Streams
                .Where(s => s.IsDefaultSelected && !s.IsAttachedPic)
                .Select(s => s.Index)
                .ToList();
        }

        var list = new List<int>();
        var v = details.Streams.FirstOrDefault(s => s.CodecType == "video" && !s.IsAttachedPic);
        var a = details.Streams.FirstOrDefault(s => s.CodecType == "audio");
        if (v is not null) list.Add(v.Index);
        if (a is not null) list.Add(a.Index);
        return list;
    }

    private static long? FindInternalKeyframeMidpoint(KeyframeIndex kfIndex, long startTicks, long endTicks)
    {
        long mid = startTicks + (endTicks - startTicks) / 2;
        long minBound = startTicks + SegmentPlanner.DefaultMinSegmentTicks;
        long maxBound = endTicks - SegmentPlanner.DefaultMinSegmentTicks;
        if (maxBound <= minBound) return null;

        long? best = null;
        long bestDiff = long.MaxValue;

        foreach (var kf in kfIndex.Keyframes)
        {
            long t = TimeSpan.FromSeconds(Math.Max(0, kf.PtsSeconds)).Ticks;
            if (t <= minBound || t >= maxBound) continue;
            long diff = Math.Abs(t - mid);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = t;
            }
        }

        return best;
    }
}
