using System.Text.RegularExpressions;
using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Multimedia.Hardware;

public sealed class EncoderDetectionService : IEncoderDetectionService
{
    private readonly IFFmpegLocator _locator;
    private readonly IProcessRunner _processRunner;
    private readonly ILoggingService _logger;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);

    private string? _cachedKey;
    private FFmpegEnvironmentStatus? _cachedStatus;

    private static readonly (string Name, VideoCodecChoice Codec, HardwarePreference Hardware)[] CandidateEncoders =
    [
        ("libx264", VideoCodecChoice.H264, HardwarePreference.Cpu),
        ("libx265", VideoCodecChoice.H265, HardwarePreference.Cpu),
        ("libsvtav1", VideoCodecChoice.Av1, HardwarePreference.Cpu),
        ("h264_nvenc", VideoCodecChoice.H264, HardwarePreference.Nvidia),
        ("hevc_nvenc", VideoCodecChoice.H265, HardwarePreference.Nvidia),
        ("h264_qsv", VideoCodecChoice.H264, HardwarePreference.Intel),
        ("hevc_qsv", VideoCodecChoice.H265, HardwarePreference.Intel),
        ("h264_amf", VideoCodecChoice.H264, HardwarePreference.Amd),
        ("hevc_amf", VideoCodecChoice.H265, HardwarePreference.Amd)
    ];

    public EncoderDetectionService(IFFmpegLocator locator, IProcessRunner processRunner, ILoggingService logger)
    {
        _locator = locator;
        _processRunner = processRunner;
        _logger = logger;
    }

    public async Task<FFmpegEnvironmentStatus> DetectEnvironmentAsync(
        string? customFFmpegDirectory = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (ffmpegPath, ffprobePath) = _locator.Locate(customFFmpegDirectory);
            string cacheKey = $"{ffmpegPath}|{ffprobePath}";

            if (!forceRefresh && _cachedStatus is not null && string.Equals(_cachedKey, cacheKey, StringComparison.OrdinalIgnoreCase))
            {
                return _cachedStatus;
            }

            if (string.IsNullOrWhiteSpace(ffmpegPath) || string.IsNullOrWhiteSpace(ffprobePath))
            {
                _cachedKey = cacheKey;
                _cachedStatus = new FFmpegEnvironmentStatus
                {
                    IsReady = false,
                    FFmpegPath = ffmpegPath,
                    FFprobePath = ffprobePath,
                    ErrorMessage = "Không tìm thấy FFmpeg hoặc FFprobe. Hãy cài đặt FFmpeg hoặc chọn thư mục chứa ffmpeg.exe & ffprobe.exe trong Cài đặt."
                };
                return _cachedStatus;
            }

            string version = await ReadVersionAsync(ffmpegPath, cancellationToken).ConfigureAwait(false);
            string listedEncoders = await ReadEncoderListAsync(ffmpegPath, cancellationToken).ConfigureAwait(false);

            // Probe each candidate encoder with a real 1-frame null encode to verify actual hardware & driver support
            var probeTasks = CandidateEncoders.Select(async candidate =>
            {
                if (!listedEncoders.Contains(candidate.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return new EncoderCapability
                    {
                        EncoderName = candidate.Name,
                        Codec = candidate.Codec,
                        Hardware = candidate.Hardware,
                        IsAvailable = false,
                        DiagnosticMessage = "Không có trong bản build FFmpeg hiện tại."
                    };
                }

                return await ProbeEncoderAsync(ffmpegPath, candidate.Name, candidate.Codec, candidate.Hardware, cancellationToken).ConfigureAwait(false);
            });

            var capabilities = await Task.WhenAll(probeTasks).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            _cachedKey = cacheKey;
            _cachedStatus = new FFmpegEnvironmentStatus
            {
                IsReady = true,
                FFmpegPath = ffmpegPath,
                FFprobePath = ffprobePath,
                Version = version,
                Encoders = capabilities
            };

            _logger.Info($"FFmpeg Ready: {version} | Available encoders: {string.Join(", ", capabilities.Where(c => c.IsAvailable).Select(c => c.EncoderName))}");
            return _cachedStatus;
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    private async Task<string> ReadVersionAsync(string ffmpegPath, CancellationToken ct)
    {
        var res = await _processRunner.RunAsync(ffmpegPath, ["-version"], ct, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        string firstLine = res.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "Unknown";
        var match = Regex.Match(firstLine, @"ffmpeg version\s+([^\s]+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : firstLine;
    }

    private async Task<string> ReadEncoderListAsync(string ffmpegPath, CancellationToken ct)
    {
        var res = await _processRunner.RunAsync(ffmpegPath, ["-hide_banner", "-encoders"], ct, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        return res.StandardOutput;
    }

    private async Task<EncoderCapability> ProbeEncoderAsync(
        string ffmpegPath,
        string encoderName,
        VideoCodecChoice codec,
        HardwarePreference hardware,
        CancellationToken ct)
    {
        string nullSink = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        IReadOnlyList<string> args =
        [
            "-hide_banner",
            "-loglevel", "error",
            "-f", "lavfi",
            "-i", "color=c=black:s=256x256:d=0.1:r=10",
            "-frames:v", "1",
            "-pix_fmt", "yuv420p",
            "-c:v", encoderName,
            "-f", "null",
            nullSink
        ];

        var res = await _processRunner.RunAsync(ffmpegPath, args, ct, TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        bool ok = res.ExitCode == 0 && !res.WasCancelled;
        string diag = ok
            ? "Đã xác minh khởi tạo thành công trên phần cứng hiện tại."
            : (string.IsNullOrWhiteSpace(res.StandardError) ? "Không thể khởi tạo encoder trên phần cứng hiện tại." : FirstLine(res.StandardError));

        return new EncoderCapability
        {
            EncoderName = encoderName,
            Codec = codec,
            Hardware = hardware,
            IsAvailable = ok,
            DiagnosticMessage = diag
        };
    }

    private static string FirstLine(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
}
