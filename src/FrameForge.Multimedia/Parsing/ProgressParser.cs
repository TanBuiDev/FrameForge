using System.Globalization;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Multimedia.Parsing;

/// <summary>
/// Parses structured key=value lines emitted by FFmpeg's `-progress pipe:1 -nostats` output.
/// Maps progress truthfully: Pass 1 (0..35%), Pass 2 (35..95%), or Single-pass (0..95%),
/// intentionally capping at 95% until OutputValidator completes verification.
/// </summary>
public sealed class ProgressParser
{
    private readonly TimeSpan _expectedDuration;
    private readonly int _passNumber;
    private readonly int _totalPasses;
    private readonly string _encoderName;
    private readonly DateTimeOffset _startTime;

    private long _outTimeUs;
    private double _fps;
    private double _speed;
    private long _totalSizeBytes;

    public ProgressParser(TimeSpan expectedDuration, int passNumber, int totalPasses, string encoderName)
    {
        _expectedDuration = expectedDuration > TimeSpan.Zero ? expectedDuration : TimeSpan.FromSeconds(1);
        _passNumber = Math.Max(1, passNumber);
        _totalPasses = Math.Max(1, totalPasses);
        _encoderName = encoderName;
        _startTime = DateTimeOffset.UtcNow;
    }

    public EncodingProgress? FeedLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        int sep = line.IndexOf('=');
        if (sep <= 0) return null;

        string key = line[..sep].Trim();
        string value = line[(sep + 1)..].Trim();

        switch (key)
        {
            case "out_time_us":
            case "out_time_ms":
                // Note: FFmpeg historically outputs microseconds even for key `out_time_ms`
                if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long us) && us >= 0)
                    _outTimeUs = us;
                break;

            case "fps":
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fps) && fps >= 0)
                    _fps = fps;
                break;

            case "speed":
                string cleanSpeed = value.TrimEnd('x', 'X', ' ');
                if (double.TryParse(cleanSpeed, NumberStyles.Float, CultureInfo.InvariantCulture, out double speed) && speed >= 0)
                    _speed = speed;
                break;

            case "total_size":
                if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes >= 0)
                    _totalSizeBytes = bytes;
                break;

            case "progress":
                return BuildSnapshot(isEnd: string.Equals(value, "end", StringComparison.OrdinalIgnoreCase));
        }

        return null;
    }

    private EncodingProgress BuildSnapshot(bool isEnd)
    {
        double passRatio = isEnd
            ? 1.0
            : Math.Clamp((_outTimeUs / 1_000_000.0) / _expectedDuration.TotalSeconds, 0.0, 0.995);

        // Never reach 100% inside FFmpeg — reserve 95..100% for OutputValidator!
        double overallPercent;
        if (_totalPasses == 2)
        {
            overallPercent = _passNumber == 1
                ? passRatio * 35.0
                : 35.0 + (passRatio * 60.0);
        }
        else
        {
            overallPercent = passRatio * 95.0;
        }

        overallPercent = Math.Clamp(Math.Round(overallPercent, 1), 0.0, 95.0);

        TimeSpan elapsed = DateTimeOffset.UtcNow - _startTime;
        TimeSpan? eta = null;
        if (!isEnd && passRatio > 0.02 && elapsed.TotalSeconds > 0.5)
        {
            double remainingPassSec = elapsed.TotalSeconds * ((1.0 - passRatio) / passRatio);
            if (_totalPasses == 2 && _passNumber == 1)
            {
                // Estimate pass 2 takes ~1.6x of pass 1
                remainingPassSec += (elapsed.TotalSeconds / passRatio) * 1.6;
            }
            eta = TimeSpan.FromSeconds(Math.Max(0, remainingPassSec));
        }

        return new EncodingProgress
        {
            Percentage = overallPercent,
            PassNumber = _passNumber,
            TotalPasses = _totalPasses,
            Elapsed = elapsed,
            EstimatedRemaining = eta,
            Speed = Math.Round(_speed, 2),
            EncodingFps = Math.Round(_fps, 1),
            CurrentOutputBytes = _totalSizeBytes,
            EncoderName = _encoderName,
            Stage = JobStatus.Compressing
        };
    }
}
