using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;

namespace FrameForge.Multimedia.Validation;

public sealed class OutputValidator : IOutputValidator
{
    private readonly IFFprobeService _ffprobeService;

    public OutputValidator(IFFprobeService ffprobeService)
    {
        _ffprobeService = ffprobeService;
    }

    public async Task<ValidationResult> ValidateAsync(
        string outputPath,
        MediaInfo sourceInfo,
        string ffprobePath,
        long? hardLimitBytes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
        {
            return new ValidationResult { IsValid = false, FailureReason = "Không tìm thấy tệp đầu ra sau khi nén." };
        }

        long actualSize = new FileInfo(outputPath).Length;
        if (actualSize <= 0)
        {
            return new ValidationResult { IsValid = false, ActualFileSizeBytes = 0, FailureReason = "Tệp đầu ra rỗng (0 bytes)." };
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
                FailureReason = $"Tệp đầu ra không thể đọc được bằng FFprobe: {ex.Message}"
            };
        }

        // Verify duration is not truncated beyond reasonable muxing tolerance
        if (sourceInfo.Duration.TotalSeconds > 0.5)
        {
            double toleranceSec = Math.Max(1.5, sourceInfo.Duration.TotalSeconds * 0.025);
            double diffSec = Math.Abs(probed.Duration.TotalSeconds - sourceInfo.Duration.TotalSeconds);
            if (diffSec > toleranceSec)
            {
                return new ValidationResult
                {
                    IsValid = false,
                    ActualFileSizeBytes = actualSize,
                    ActualDuration = probed.Duration,
                    ActualWidth = probed.DisplayWidth,
                    ActualHeight = probed.DisplayHeight,
                    ActualFps = probed.FrameRate,
                    FailureReason = $"Thời lượng tệp đầu ra ({probed.Duration:mm\\:ss\\.f}) sai lệch quá mức so với tệp gốc ({sourceInfo.Duration:mm\\:ss\\.f})."
                };
            }
        }

        // Verify aspect ratio preserved within 3% (accounts for even-dimension rounding on odd sources)
        double aspectDiff = Math.Abs(probed.AspectRatio - sourceInfo.AspectRatio) / Math.Max(sourceInfo.AspectRatio, 0.1);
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
                FailureReason = $"Tỷ lệ khung hình bị biến dạng ({probed.ResolutionLabel} so với gốc {sourceInfo.ResolutionLabel})."
            };
        }

        // Strict target size limit check (< hardLimitBytes)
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
                FailureReason = $"Dung lượng đầu ra ({actualSize:N0} bytes) vượt giới hạn mục tiêu ({hardLimitBytes.Value:N0} bytes)."
            };
        }

        return new ValidationResult
        {
            IsValid = true,
            ActualFileSizeBytes = actualSize,
            ActualDuration = probed.Duration,
            ActualWidth = probed.DisplayWidth,
            ActualHeight = probed.DisplayHeight,
            ActualFps = probed.FrameRate,
            ExceedsSizeLimit = false
        };
    }
}
