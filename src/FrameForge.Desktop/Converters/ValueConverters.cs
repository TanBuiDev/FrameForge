using System.Globalization;
using System.Windows;
using System.Windows.Data;
using FrameForge.Domain.Enums;

namespace FrameForge.Desktop.Converters;

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes || bytes <= 0) return "0 MB";
        if (bytes >= 1_000_000_000L)
            return $"{bytes / 1_000_000_000.0:F2} GB";
        if (bytes >= 1_000_000L)
            return $"{bytes / 1_000_000.0:F1} MB";
        if (bytes >= 1_000L)
            return $"{bytes / 1_000.0:F0} KB";
        return $"{bytes} B";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class DurationConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is TimeSpan ts)
        {
            return ts.TotalHours >= 1
                ? ts.ToString(@"hh\:mm\:ss")
                : ts.ToString(@"mm\:ss");
        }
        return "00:00";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is true;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isNotNull = value is not null
                         && (value is not string s || !string.IsNullOrWhiteSpace(s))
                         && (value is not int i || i > 0);
        if (Invert) isNotNull = !isNotNull;
        return isNotNull ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}

public sealed class JobStatusToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        JobStatus.Pending => "Đang chờ",
        JobStatus.Analyzing => "Đang phân tích",
        JobStatus.Compressing => "Đang nén",
        JobStatus.Validating => "Đang kiểm tra đầu ra",
        JobStatus.Retrying => "Đang thử lại",
        JobStatus.Completed => "Hoàn thành",
        JobStatus.Failed => "Thất bại",
        JobStatus.Cancelled => "Đã hủy",
        _ => string.Empty
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
