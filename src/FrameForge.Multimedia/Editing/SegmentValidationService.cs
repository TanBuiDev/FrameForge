using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;

namespace FrameForge.Multimedia.Editing;

public sealed class SegmentValidationService : ISegmentValidationService
{
    private readonly IFFprobeService _ffprobeService;
    private readonly IProcessRunner _processRunner;

    public SegmentValidationService(IFFprobeService ffprobeService, IProcessRunner processRunner)
    {
        _ffprobeService = ffprobeService;
        _processRunner = processRunner;
    }

    public async Task<ValidationResult> ValidateSegmentAsync(
        string outputPath,
        TimeSpan expectedDuration,
        double sourceAspectRatio,
        string ffprobePath,
        string? ffmpegPath,
        long? hardLimitBytes,
        bool strictDecodeCheck = false,
        bool exactTolerance = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
        {
            return new ValidationResult { IsValid = false, FailureReason = "Không tìm thấy tệp đoạn đầu ra." };
        }

        long actualSize = new FileInfo(outputPath).Length;
        if (actualSize <= 0)
        {
            return new ValidationResult { IsValid = false, ActualFileSizeBytes = 0, FailureReason = "Tệp đoạn đầu ra rỗng (0 bytes)." };
        }

        MediaInfo probed;
        try
        {
            probed = await _ffprobeService.ProbeAsync(outputPath, ffprobePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new ValidationResult
            {
                IsValid = false,
                ActualFileSizeBytes = actualSize,
                FailureReason = $"FFprobe không thể đọc đoạn đầu ra: {ex.Message}"
            };
        }

        if (expectedDuration.TotalSeconds > 0.25)
        {
            double toleranceSec = exactTolerance
                ? Math.Max(0.35, expectedDuration.TotalSeconds * 0.015)
                : Math.Max(2.0, expectedDuration.TotalSeconds * 0.05);

            double diff = Math.Abs(probed.Duration.TotalSeconds - expectedDuration.TotalSeconds);
            if (diff > toleranceSec)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    ActualFileSizeBytes = actualSize,
                    ActualDuration = probed.Duration,
                    ActualWidth = probed.DisplayWidth,
                    ActualHeight = probed.DisplayHeight,
                    ActualFps = probed.FrameRate,
                    FailureReason = $"Thời lượng đoạn ({probed.Duration:mm\\:ss\\.ff}) sai lệch quá mức so với dự kiến ({expectedDuration:mm\\:ss\\.ff})."
                };
            }
        }

        if (sourceAspectRatio > 0)
        {
            double aspectDiff = Math.Abs(probed.AspectRatio - sourceAspectRatio) / Math.Max(sourceAspectRatio, 0.1);
            if (aspectDiff > 0.03)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    ActualFileSizeBytes = actualSize,
                    ActualDuration = probed.Duration,
                    ActualWidth = probed.DisplayWidth,
                    ActualHeight = probed.DisplayHeight,
                    ActualFps = probed.FrameRate,
                    FailureReason = $"Tỷ lệ khung hình bị biến dạng ({probed.ResolutionLabel})."
                };
            }
        }

        if (strictDecodeCheck && !string.IsNullOrWhiteSpace(ffmpegPath))
        {
            string nullSink = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
            IReadOnlyList<string> decodeArgs =
            [
                "-v", "error",
                "-xerror",
                "-i", outputPath,
                "-f", "null",
                nullSink
            ];
            var decRes = await _processRunner.RunAsync(ffmpegPath, decodeArgs, cancellationToken, TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            if (decRes.ExitCode != 0)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    ActualFileSizeBytes = actualSize,
                    ActualDuration = probed.Duration,
                    ActualWidth = probed.DisplayWidth,
                    ActualHeight = probed.DisplayHeight,
                    ActualFps = probed.FrameRate,
                    FailureReason = $"Kiểm tra giải mã thất bại: {decRes.StandardError.Trim()}"
                };
            }
        }

        // Strict size check: strictly less than hardLimitBytes (e.g. < 20,000,000 bytes)
        if (hardLimitBytes.HasValue && actualSize >= hardLimitBytes.Value)
        {
            return new ValidationResult
            {
                IsValid = false,
                ActualFileSizeBytes = actualSize,
                ActualDuration = probed.Duration,
                ActualWidth = probed.DisplayWidth,
                ActualHeight = probed.DisplayHeight,
                ActualFps = probed.FrameRate,
                ExceedsSizeLimit = true,
                FailureReason = $"Dung lượng đoạn ({actualSize:N0} bytes) đạt hoặc vượt giới hạn ({hardLimitBytes.Value:N0} bytes)."
            };
        }

        return new ValidationResult
        {
            IsValid = true,
            ActualFileSizeBytes = actualSize,
            ActualDuration = probed.Duration,
            ActualWidth = probed.DisplayWidth,
            ActualHeight = probed.DisplayHeight,
            ActualFps = probed.FrameRate
        };
    }
}
