using System.Diagnostics;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Planning;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Queue;

public sealed record JobExecutionResult
{
    public JobStatus FinalStatus { get; init; }
    public string? OutputFilePath { get; init; }
    public long OriginalSizeBytes { get; init; }
    public long OutputSizeBytes { get; init; }
    public TimeSpan ProcessingDuration { get; init; }
    public string EncoderUsed { get; init; } = string.Empty;
    public int OutputWidth { get; init; }
    public int OutputHeight { get; init; }
    public double OutputFps { get; init; }
    public double ReductionPercent => OriginalSizeBytes > 0
        ? Math.Round((1.0 - (double)OutputSizeBytes / OriginalSizeBytes) * 100.0, 1)
        : 0;
    public string OutputSpecSummary => $"{OutputWidth}×{OutputHeight} • {OutputFps:0.##} FPS ({EncoderUsed})";
    public int AttemptsUsed { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> Notices { get; init; } = [];
}

public sealed class JobExecutionService
{
    private readonly IFFprobeService _ffprobeService;
    private readonly IFFmpegService _ffmpegService;
    private readonly IOutputValidator _outputValidator;
    private readonly IEncoderDetectionService _encoderDetection;
    private readonly CompressionPlanner _planner;
    private readonly ITempFileManager _tempFileManager;
    private readonly IDiskSpaceChecker _diskSpaceChecker;
    private readonly HistoryService _historyService;
    private readonly ILoggingService _logger;

    public JobExecutionService(
        IFFprobeService ffprobeService,
        IFFmpegService ffmpegService,
        IOutputValidator outputValidator,
        IEncoderDetectionService encoderDetection,
        CompressionPlanner planner,
        ITempFileManager tempFileManager,
        IDiskSpaceChecker diskSpaceChecker,
        HistoryService historyService,
        ILoggingService logger)
    {
        _ffprobeService = ffprobeService;
        _ffmpegService = ffmpegService;
        _outputValidator = outputValidator;
        _encoderDetection = encoderDetection;
        _planner = planner;
        _tempFileManager = tempFileManager;
        _diskSpaceChecker = diskSpaceChecker;
        _historyService = historyService;
        _logger = logger;
    }

    public async Task<JobExecutionResult> ExecuteAsync(
        string inputFilePath,
        CompressionPreset preset,
        AppSettings settings,
        MediaInfo? preProbedInfo = null,
        string? customOutputDirectory = null,
        IProgress<EncodingProgress>? progress = null,
        Action<JobStatus, string?>? onStatusChanged = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var notices = new List<string>();
        MediaInfo? sourceInfo = preProbedInfo;
        string encoderUsed = string.Empty;
        int attemptsUsed = 0;

        try
        {
            var env = await _encoderDetection.DetectEnvironmentAsync(settings.CustomFFmpegDirectory, false, cancellationToken).ConfigureAwait(false);
            if (!env.IsReady || string.IsNullOrWhiteSpace(env.FFmpegPath) || string.IsNullOrWhiteSpace(env.FFprobePath))
            {
                return await FinalizeFailureAsync(inputFilePath, sourceInfo, preset, sw.Elapsed, env.ErrorMessage ?? "FFmpeg chưa sẵn sàng.", notices, cancellationToken).ConfigureAwait(false);
            }

            if (sourceInfo is null)
            {
                onStatusChanged?.Invoke(JobStatus.Analyzing, "Đang phân tích video nguồn...");
                sourceInfo = await _ffprobeService.ProbeAsync(inputFilePath, env.FFprobePath, cancellationToken).ConfigureAwait(false);
            }

            // Verify sufficient disk space before encoding
            string targetDirForDisk = !string.IsNullOrWhiteSpace(customOutputDirectory)
                ? customOutputDirectory
                : (settings.UseSourceDirectoryForOutput
                    ? (Path.GetDirectoryName(inputFilePath) ?? Environment.CurrentDirectory)
                    : (settings.CustomOutputDirectory ?? Path.GetDirectoryName(inputFilePath) ?? Environment.CurrentDirectory));

            long estimatedRequired = preset.HardLimitBytes ?? Math.Max(sourceInfo.FileSizeBytes, 50_000_000L);
            if (!_diskSpaceChecker.HasSufficientSpace(targetDirForDisk, estimatedRequired, out long availBytes))
            {
                string msg = $"Không đủ dung lượng ổ đĩa tại '{targetDirForDisk}'. Còn trống {availBytes / 1_000_000.0:F1} MB.";
                return await FinalizeFailureAsync(inputFilePath, sourceInfo, preset, sw.Elapsed, msg, notices, cancellationToken).ConfigureAwait(false);
            }

            int maxAttempts = preset.Mode == CompressionMode.TargetFileSize ? Math.Clamp(settings.MaxRetries, 1, 5) : 1;
            long? overrideBitrateBps = null;
            bool forceCpuFallback = false;

            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attemptsUsed = attempt;

                var plan = _planner.CreatePlan(
                    sourceInfo,
                    preset,
                    env,
                    settings,
                    customOutputDirectory,
                    overrideVideoBitrateBps: overrideBitrateBps,
                    attemptNumber: attempt,
                    forceCpuFallback: forceCpuFallback);

                encoderUsed = plan.VideoEncoder;
                if (!string.IsNullOrWhiteSpace(plan.FallbackNotice) && !notices.Contains(plan.FallbackNotice))
                {
                    notices.Add(plan.FallbackNotice);
                }

                onStatusChanged?.Invoke(
                    attempt == 1 ? JobStatus.Compressing : JobStatus.Retrying,
                    attempt == 1
                        ? $"Đang nén ({plan.VideoEncoder}{(plan.UseTwoPass ? ", Two-Pass" : "")})..."
                        : $"Đang thử lại lần {attempt}/{maxAttempts} với bitrate điều chỉnh ({plan.VideoBitrateBps / 1000} kbps)...");

                _logger.Info($"Start encode attempt {attempt}/{maxAttempts}: '{sourceInfo.FileName}' -> encoder={plan.VideoEncoder}, twoPass={plan.UseTwoPass}, vBitrate={plan.VideoBitrateBps}, target={plan.TargetBytes}");

                try
                {
                    var execResult = await _ffmpegService.ExecutePlanAsync(
                        plan,
                        sourceInfo.Duration,
                        env.FFmpegPath,
                        progress,
                        cancellationToken).ConfigureAwait(false);

                    if (execResult.WasCancelled || cancellationToken.IsCancellationRequested)
                    {
                        _tempFileManager.SafeDeleteFile(plan.TempOutputFilePath);
                        _tempFileManager.CleanupPassLogs(plan.PassLogPrefix);
                        onStatusChanged?.Invoke(JobStatus.Cancelled, "Đã hủy tác vụ.");
                        return new JobExecutionResult
                        {
                            FinalStatus = JobStatus.Cancelled,
                            OriginalSizeBytes = sourceInfo.FileSizeBytes,
                            ProcessingDuration = sw.Elapsed,
                            EncoderUsed = encoderUsed,
                            AttemptsUsed = attemptsUsed,
                            ErrorMessage = "Tác vụ đã bị hủy bởi người dùng.",
                            Notices = notices
                        };
                    }

                    if (execResult.ExitCode != 0)
                    {
                        _tempFileManager.SafeDeleteFile(plan.TempOutputFilePath);
                        _tempFileManager.CleanupPassLogs(plan.PassLogPrefix);

                        // Automatic GPU -> CPU fallback when hardware encoder fails at runtime
                        if (plan.ResolvedHardware != HardwarePreference.Cpu && !forceCpuFallback)
                        {
                            string fbMsg = $"Bộ mã hóa phần cứng ({plan.VideoEncoder}) gặp lỗi khi chạy. Tự động chuyển sang CPU (libx264/libx265) để tiếp tục.";
                            _logger.Warn($"{fbMsg} | stderr: {execResult.StandardError}");
                            notices.Add(fbMsg);
                            forceCpuFallback = true;
                            maxAttempts = Math.Max(maxAttempts, attempt + 1);
                            continue;
                        }

                        string errDetail = ExtractRelevantError(execResult.StandardError);
                        return await FinalizeFailureAsync(inputFilePath, sourceInfo, preset, sw.Elapsed, $"FFmpeg dừng với mã lỗi {execResult.ExitCode}: {errDetail}", notices, cancellationToken, encoderUsed, attemptsUsed).ConfigureAwait(false);
                    }

                    // Validation stage (hold progress at 96% until output integrity and size limit are proven)
                    onStatusChanged?.Invoke(JobStatus.Validating, "Đang kiểm tra tệp đầu ra...");
                    progress?.Report(new EncodingProgress
                    {
                        Percentage = 96.0,
                        PassNumber = plan.UseTwoPass ? 2 : 1,
                        TotalPasses = plan.UseTwoPass ? 2 : 1,
                        Elapsed = sw.Elapsed,
                        EncoderName = plan.VideoEncoder,
                        Stage = JobStatus.Validating
                    });

                    var validation = await _outputValidator.ValidateAsync(
                        plan.TempOutputFilePath,
                        sourceInfo,
                        env.FFprobePath,
                        plan.HardLimitBytes,
                        cancellationToken).ConfigureAwait(false);

                    _tempFileManager.CleanupPassLogs(plan.PassLogPrefix);

                    if (validation.IsValid)
                    {
                        // Re-resolve output path right before atomic move in case of concurrent same-name jobs
                        string finalPath = File.Exists(plan.OutputFilePath)
                            ? _tempFileManager.ResolveOutputPath(
                                sourceInfo.FilePath,
                                Path.GetDirectoryName(plan.OutputFilePath),
                                preset.OutputSuffix,
                                CompatibilityChecker.GetFileExtension(plan.Container),
                                settings.ConflictPolicy)
                            : plan.OutputFilePath;

                        File.Move(plan.TempOutputFilePath, finalPath, overwrite: false);

                        progress?.Report(new EncodingProgress
                        {
                            Percentage = 100.0,
                            PassNumber = plan.UseTwoPass ? 2 : 1,
                            TotalPasses = plan.UseTwoPass ? 2 : 1,
                            Elapsed = sw.Elapsed,
                            CurrentOutputBytes = validation.ActualFileSizeBytes,
                            EncoderName = plan.VideoEncoder,
                            Stage = JobStatus.Completed
                        });

                        onStatusChanged?.Invoke(JobStatus.Completed, "Hoàn thành và đã xác minh tệp đầu ra.");

                        await _historyService.AddAsync(new HistoryEntry
                        {
                            InputFileName = sourceInfo.FileName,
                            InputFilePath = sourceInfo.FilePath,
                            OutputFilePath = finalPath,
                            OriginalSizeBytes = sourceInfo.FileSizeBytes,
                            OutputSizeBytes = validation.ActualFileSizeBytes,
                            ProcessingDurationSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                            PresetName = preset.Name,
                            EncoderUsed = plan.VideoEncoder,
                            OutputResolution = $"{validation.ActualWidth}×{validation.ActualHeight}",
                            OutputFps = validation.ActualFps,
                            Status = JobStatus.Completed
                        }, CancellationToken.None).ConfigureAwait(false);

                        _logger.Info($"Completed '{sourceInfo.FileName}' -> '{finalPath}' ({sourceInfo.FileSizeBytes:N0} -> {validation.ActualFileSizeBytes:N0} bytes) in {sw.Elapsed.TotalSeconds:F1}s");

                        return new JobExecutionResult
                        {
                            FinalStatus = JobStatus.Completed,
                            OutputFilePath = finalPath,
                            OriginalSizeBytes = sourceInfo.FileSizeBytes,
                            OutputSizeBytes = validation.ActualFileSizeBytes,
                            ProcessingDuration = sw.Elapsed,
                            EncoderUsed = plan.VideoEncoder,
                            OutputWidth = validation.ActualWidth,
                            OutputHeight = validation.ActualHeight,
                            OutputFps = validation.ActualFps,
                            AttemptsUsed = attemptsUsed,
                            Notices = notices
                        };
                    }

                    // Overshot target size -> delete temp file & retry with proportionally reduced bitrate
                    _tempFileManager.SafeDeleteFile(plan.TempOutputFilePath);

                    if (validation.ExceedsSizeLimit && attempt < maxAttempts && plan.VideoBitrateBps.HasValue && plan.TargetBytes.HasValue)
                    {
                        overrideBitrateBps = TargetSizeCalculator.CalculateRetryVideoBitrate(
                            plan.VideoBitrateBps.Value,
                            validation.ActualFileSizeBytes,
                            plan.TargetBytes.Value);

                        // On retry, also switch to CPU 2-pass if GPU overshot target size
                        if (plan.ResolvedHardware != HardwarePreference.Cpu)
                        {
                            forceCpuFallback = true;
                            notices.Add($"Đầu ra từ GPU vượt giới hạn ({validation.ActualFileSizeBytes:N0} bytes). Chuyển sang CPU Two-Pass để kiểm soát dung lượng chính xác hơn.");
                        }

                        _logger.Warn($"Attempt {attempt} exceeded limit ({validation.ActualFileSizeBytes:N0} >= {plan.HardLimitBytes:N0}). Retrying with {overrideBitrateBps / 1000} kbps.");
                        continue;
                    }

                    return await FinalizeFailureAsync(
                        inputFilePath, sourceInfo, preset, sw.Elapsed,
                        validation.FailureReason ?? "Tệp đầu ra không đạt tiêu chuẩn kiểm tra.",
                        notices, cancellationToken, encoderUsed, attemptsUsed).ConfigureAwait(false);
                }
                catch
                {
                    _tempFileManager.SafeDeleteFile(plan.TempOutputFilePath);
                    _tempFileManager.CleanupPassLogs(plan.PassLogPrefix);
                    throw;
                }
            }

            return await FinalizeFailureAsync(
                inputFilePath, sourceInfo, preset, sw.Elapsed,
                "Không thể đạt dung lượng mục tiêu sau số lần thử lại tối đa. Hãy giảm độ phân giải, giảm FPS hoặc tăng giới hạn dung lượng.",
                notices, cancellationToken, encoderUsed, attemptsUsed).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            onStatusChanged?.Invoke(JobStatus.Cancelled, "Đã hủy tác vụ.");
            return new JobExecutionResult
            {
                FinalStatus = JobStatus.Cancelled,
                OriginalSizeBytes = sourceInfo?.FileSizeBytes ?? 0,
                ProcessingDuration = sw.Elapsed,
                EncoderUsed = encoderUsed,
                AttemptsUsed = attemptsUsed,
                ErrorMessage = "Tác vụ đã bị hủy.",
                Notices = notices
            };
        }
        catch (Exception ex)
        {
            _logger.Error($"Job execution error for '{inputFilePath}'", ex);
            onStatusChanged?.Invoke(JobStatus.Failed, ex.Message);
            return await FinalizeFailureAsync(inputFilePath, sourceInfo, preset, sw.Elapsed, ex.Message, notices, CancellationToken.None, encoderUsed, attemptsUsed).ConfigureAwait(false);
        }
    }

    private async Task<JobExecutionResult> FinalizeFailureAsync(
        string inputFilePath,
        MediaInfo? sourceInfo,
        CompressionPreset preset,
        TimeSpan elapsed,
        string errorMessage,
        List<string> notices,
        CancellationToken ct,
        string encoderUsed = "",
        int attemptsUsed = 0)
    {
        try
        {
            await _historyService.AddAsync(new HistoryEntry
            {
                InputFileName = sourceInfo?.FileName ?? Path.GetFileName(inputFilePath),
                InputFilePath = inputFilePath,
                OriginalSizeBytes = sourceInfo?.FileSizeBytes ?? 0,
                OutputSizeBytes = 0,
                ProcessingDurationSeconds = Math.Round(elapsed.TotalSeconds, 2),
                PresetName = preset.Name,
                EncoderUsed = encoderUsed,
                Status = JobStatus.Failed,
                ErrorMessage = errorMessage
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Ignore history save failures on error path
        }

        return new JobExecutionResult
        {
            FinalStatus = JobStatus.Failed,
            OriginalSizeBytes = sourceInfo?.FileSizeBytes ?? 0,
            ProcessingDuration = elapsed,
            EncoderUsed = encoderUsed,
            AttemptsUsed = attemptsUsed,
            ErrorMessage = errorMessage,
            Notices = notices
        };
    }

    private static string ExtractRelevantError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return "Không có chi tiết lỗi từ FFmpeg.";
        var lines = stderr.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? "Lỗi không xác định." : string.Join(" | ", lines.TakeLast(3));
    }
}
