using System.Diagnostics;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Planning;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Editing;

public sealed class ConcatExecutionService
{
    private readonly IEditingProbeService _probeService;
    private readonly IEncoderDetectionService _encoderDetection;
    private readonly IProcessRunner _processRunner;
    private readonly IFFmpegService _ffmpegService;
    private readonly ISegmentValidationService _validator;
    private readonly CompressionPlanner _compressionPlanner;
    private readonly ITempFileManager _tempFileManager;
    private readonly HistoryService _historyService;
    private readonly ILoggingService _logger;
    private readonly EditingCommandFactory _commandFactory;

    public ConcatExecutionService(
        IEditingProbeService probeService,
        IEncoderDetectionService encoderDetection,
        IProcessRunner processRunner,
        IFFmpegService ffmpegService,
        ISegmentValidationService validator,
        CompressionPlanner compressionPlanner,
        ITempFileManager tempFileManager,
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
        _historyService = historyService;
        _logger = logger;
        _commandFactory = commandFactory;
    }

    public async Task<ConcatPreflightResult> PreflightAsync(
        IReadOnlyList<string> inputPaths,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (inputPaths.Count < 2)
        {
            return new ConcatPreflightResult
            {
                IsCompatibleForStreamCopy = false,
                IncompatibilityReasons = ["Cần ít nhất 2 tệp video để ghép."]
            };
        }

        var env = await _encoderDetection.DetectEnvironmentAsync(settings.CustomFFmpegDirectory, false, cancellationToken).ConfigureAwait(false);
        if (!env.IsReady || string.IsNullOrWhiteSpace(env.FFprobePath))
            throw new InvalidOperationException(env.ErrorMessage ?? "FFprobe chưa sẵn sàng.");

        var details = new List<DetailedMediaInfo>(inputPaths.Count);
        foreach (string p in inputPaths)
        {
            details.Add(await _probeService.ProbeDetailedAsync(p, env.FFprobePath, cancellationToken).ConfigureAwait(false));
        }

        var reasons = new List<string>();
        var first = details[0];
        var firstVideo = first.Streams.FirstOrDefault(s => s.CodecType == "video" && !s.IsAttachedPic);
        var firstAudio = first.Streams.FirstOrDefault(s => s.CodecType == "audio");

        for (int i = 1; i < details.Count; i++)
        {
            var curr = details[i];
            var v = curr.Streams.FirstOrDefault(s => s.CodecType == "video" && !s.IsAttachedPic);
            var a = curr.Streams.FirstOrDefault(s => s.CodecType == "audio");

            if (firstVideo is null || v is null)
            {
                reasons.Add($"Tệp '{curr.BaseInfo.FileName}' thiếu luồng video.");
                continue;
            }

            if (!string.Equals(firstVideo.CodecName, v.CodecName, StringComparison.OrdinalIgnoreCase))
                reasons.Add($"Codec video khác nhau ({firstVideo.CodecName} vs {v.CodecName} ở '{curr.BaseInfo.FileName}').");

            if (firstVideo.Width != v.Width || firstVideo.Height != v.Height)
                reasons.Add($"Độ phân giải khác nhau ({firstVideo.Width}×{firstVideo.Height} vs {v.Width}×{v.Height} ở '{curr.BaseInfo.FileName}').");

            if (!string.Equals(firstVideo.PixelFormat, v.PixelFormat, StringComparison.OrdinalIgnoreCase))
                reasons.Add($"Pixel format khác nhau ({firstVideo.PixelFormat} vs {v.PixelFormat} ở '{curr.BaseInfo.FileName}').");

            if ((firstAudio is null) != (a is null))
            {
                reasons.Add($"Sự hiện diện âm thanh không đồng nhất ở '{curr.BaseInfo.FileName}'.");
            }
            else if (firstAudio is not null && a is not null)
            {
                if (!string.Equals(firstAudio.CodecName, a.CodecName, StringComparison.OrdinalIgnoreCase)
                    || firstAudio.SampleRate != a.SampleRate
                    || firstAudio.Channels != a.Channels)
                {
                    reasons.Add($"Thông số audio không khớp ({firstAudio.CodecName}/{firstAudio.SampleRate}Hz/{firstAudio.Channels}ch vs {a.CodecName}/{a.SampleRate}Hz/{a.Channels}ch ở '{curr.BaseInfo.FileName}').");
                }
            }
        }

        var totalDuration = TimeSpan.FromTicks(details.Sum(d => d.BaseInfo.Duration.Ticks));
        return new ConcatPreflightResult
        {
            IsCompatibleForStreamCopy = reasons.Count == 0,
            IncompatibilityReasons = reasons.Distinct().ToList(),
            FileDetails = details,
            TotalExpectedDuration = totalDuration
        };
    }

    public async Task<ConcatJobResult> ExecuteAsync(
        ConcatRequest request,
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
                return new ConcatJobResult { FinalStatus = JobStatus.Failed, ProcessingDuration = sw.Elapsed, ErrorMessage = env.ErrorMessage ?? "FFmpeg chưa sẵn sàng." };
            }

            progress?.Report((10, "Đang kiểm tra tính tương thích các tệp ghép..."));
            var preflight = await PreflightAsync(request.InputPaths, settings, cancellationToken).ConfigureAwait(false);

            if (!preflight.IsCompatibleForStreamCopy && !request.NormalizeIfIncompatible)
            {
                return new ConcatJobResult
                {
                    FinalStatus = JobStatus.Failed,
                    ProcessingDuration = sw.Elapsed,
                    ErrorMessage = "Các tệp không đồng nhất để ghép Stream Copy:\n• " + string.Join("\n• ", preflight.IncompatibilityReasons)
                };
            }

            string firstInput = request.InputPaths[0];
            string outputDir = !string.IsNullOrWhiteSpace(request.OutputDirectory)
                ? request.OutputDirectory
                : (settings.UseSourceDirectoryForOutput
                    ? (Path.GetDirectoryName(firstInput) ?? Environment.CurrentDirectory)
                    : (settings.CustomOutputDirectory ?? Path.GetDirectoryName(firstInput) ?? Environment.CurrentDirectory));
            Directory.CreateDirectory(outputDir);

            string ext = CompatibilityChecker.GetFileExtension(request.Container);
            string baseStub = Path.Combine(outputDir, $"{request.OutputFileName}{ext}");
            string finalOutputPath = _tempFileManager.ResolveOutputPath(baseStub, outputDir, string.Empty, ext, settings.ConflictPolicy);

            stagingDir = Path.Combine(outputDir, $".frameforge_concat_{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDir);
            string stagedOutput = Path.Combine(stagingDir, $"merged{ext}");

            IReadOnlyList<string> filesToConcat = request.InputPaths;
            bool usedCopy = preflight.IsCompatibleForStreamCopy;

            if (!preflight.IsCompatibleForStreamCopy && request.NormalizeIfIncompatible)
            {
                warnings.Add("Các tệp nguồn không đồng nhất; đã chuẩn hóa (normalize) trước khi ghép.");
                var firstDetails = preflight.FileDetails[0];
                var normPreset = (request.NormalizePreset ?? BuiltInPresets.All.First(p => p.Id == "balanced")) with
                {
                    Container = request.Container,
                    MaxWidth = firstDetails.BaseInfo.DisplayWidth,
                    MaxHeight = firstDetails.BaseInfo.DisplayHeight,
                    TargetFps = firstDetails.BaseInfo.FrameRate > 0 ? firstDetails.BaseInfo.FrameRate : 30
                };

                var normalizedPaths = new List<string>(request.InputPaths.Count);
                for (int i = 0; i < request.InputPaths.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report((15 + 60.0 * i / request.InputPaths.Count, $"Đang chuẩn hóa tệp {i + 1}/{request.InputPaths.Count}..."));
                    string normPath = Path.Combine(stagingDir, $"norm_{i:D3}{ext}");
                    var info = preflight.FileDetails[i].BaseInfo;
                    var plan = _compressionPlanner.CreatePlan(info, normPreset, env, settings, stagingDir) with
                    {
                        TempOutputFilePath = normPath
                    };

                    var normRes = await _ffmpegService.ExecutePlanAsync(plan, info.Duration, env.FFmpegPath!, null, cancellationToken).ConfigureAwait(false);
                    _tempFileManager.CleanupPassLogs(plan.PassLogPrefix);
                    if (normRes.ExitCode != 0)
                        throw new InvalidOperationException($"Chuẩn hóa tệp '{info.FileName}' thất bại: {normRes.StandardError}");

                    normalizedPaths.Add(normPath);
                }

                filesToConcat = normalizedPaths;
            }

            progress?.Report((80, "Đang ghép các đoạn video..."));
            string manifestTxt = _commandFactory.BuildConcatManifest(filesToConcat);
            var concatArgs = _commandFactory.BuildConcatStdin(
                stagedOutput,
                request.Container,
                request.PreserveMetadata ? filesToConcat[0] : null,
                null);

            var concatRes = await _processRunner.RunStreamingAsync(
                env.FFmpegPath!,
                concatArgs,
                standardInputText: manifestTxt,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (concatRes.WasCancelled) throw new OperationCanceledException(cancellationToken);
            if (concatRes.ExitCode != 0 || !File.Exists(stagedOutput))
                throw new InvalidOperationException($"Ghép video thất bại: {concatRes.StandardError}");

            progress?.Report((94, "Đang xác minh tệp ghép..."));
            var firstAspect = preflight.FileDetails[0].BaseInfo.AspectRatio;
            var val = await _validator.ValidateSegmentAsync(
                stagedOutput,
                preflight.TotalExpectedDuration,
                firstAspect,
                env.FFprobePath!,
                env.FFmpegPath,
                hardLimitBytes: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!val.IsValid)
                throw new InvalidOperationException(val.FailureReason ?? "Tệp ghép không hợp lệ.");

            File.Move(stagedOutput, finalOutputPath, overwrite: false);

            await _historyService.AddAsync(new HistoryEntry
            {
                InputFileName = $"Ghép {request.InputPaths.Count} video",
                InputFilePath = request.InputPaths[0],
                OutputFilePath = finalOutputPath,
                OutputFilePaths = [finalOutputPath],
                OriginalSizeBytes = preflight.FileDetails.Sum(d => d.BaseInfo.FileSizeBytes),
                OutputSizeBytes = val.ActualFileSizeBytes,
                ProcessingDurationSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                PresetName = usedCopy ? "Concat (Stream Copy)" : "Concat (Normalized)",
                EncoderUsed = usedCopy ? "copy" : "re-encode",
                OutputResolution = $"{val.ActualWidth}×{val.ActualHeight}",
                OutputFps = val.ActualFps,
                Status = JobStatus.Completed
            }, CancellationToken.None).ConfigureAwait(false);

            progress?.Report((100, "Ghép video hoàn tất!"));
            return new ConcatJobResult
            {
                FinalStatus = JobStatus.Completed,
                OutputFilePath = finalOutputPath,
                OutputSizeBytes = val.ActualFileSizeBytes,
                ActualDuration = val.ActualDuration,
                ProcessingDuration = sw.Elapsed,
                UsedStreamCopy = usedCopy,
                Warnings = warnings
            };
        }
        catch (OperationCanceledException)
        {
            return new ConcatJobResult { FinalStatus = JobStatus.Cancelled, ProcessingDuration = sw.Elapsed, ErrorMessage = "Đã hủy ghép video." };
        }
        catch (Exception ex)
        {
            _logger.Error("ConcatExecutionService failed", ex);
            return new ConcatJobResult { FinalStatus = JobStatus.Failed, ProcessingDuration = sw.Elapsed, ErrorMessage = ex.Message, Warnings = warnings };
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(stagingDir) && Directory.Exists(stagingDir))
            {
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
            }
        }
    }
}
