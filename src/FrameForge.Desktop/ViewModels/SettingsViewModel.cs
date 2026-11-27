using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Services;
using FrameForge.Desktop.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using Microsoft.Win32;

namespace FrameForge.Desktop.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly IEncoderDetectionService _encoderDetection;
    private readonly IShellService _shellService;

    public event Action<FFmpegEnvironmentStatus>? EnvironmentRefreshed;

    public IReadOnlyList<ThemePreference> ThemeOptions { get; } = Enum.GetValues<ThemePreference>();
    public IReadOnlyList<LanguagePreference> LanguageOptions { get; } = Enum.GetValues<LanguagePreference>();
    public IReadOnlyList<HardwarePreference> HardwareOptions { get; } = Enum.GetValues<HardwarePreference>();
    public IReadOnlyList<int> ParallelJobOptions { get; } = [1, 2, 3, 4];

    public ObservableCollection<EncoderCapability> DetectedEncoders { get; } = [];

    [ObservableProperty] private ThemePreference _selectedTheme = ThemePreference.System;
    [ObservableProperty] private LanguagePreference _selectedLanguage = LanguagePreference.Vietnamese;
    [ObservableProperty] private string _customFFmpegDirectory = string.Empty;
    [ObservableProperty] private HardwarePreference _defaultHardware = HardwarePreference.Auto;
    [ObservableProperty] private bool _useSourceDirectoryForOutput = true;
    [ObservableProperty] private string _customOutputDirectory = string.Empty;
    [ObservableProperty] private int _maxParallelJobs = 1;
    [ObservableProperty] private int _maxRetries = 3;

    [ObservableProperty] private bool _isFFmpegReady;
    [ObservableProperty] private string _ffmpegPathDisplay = string.Empty;
    [ObservableProperty] private string _ffprobePathDisplay = string.Empty;
    [ObservableProperty] private string _ffmpegVersionDisplay = string.Empty;
    [ObservableProperty] private string _statusBanner = string.Empty;
    [ObservableProperty] private bool _isProbing;

    public SettingsViewModel(
        SettingsService settingsService,
        IEncoderDetectionService encoderDetection,
        IShellService shellService)
    {
        _settingsService = settingsService;
        _encoderDetection = encoderDetection;
        _shellService = shellService;
    }

    public async Task LoadAsync()
    {
        var s = await _settingsService.LoadAsync();
        SelectedTheme = s.Theme;
        SelectedLanguage = s.Language;
        CustomFFmpegDirectory = s.CustomFFmpegDirectory ?? string.Empty;
        DefaultHardware = s.DefaultHardwarePreference;
        UseSourceDirectoryForOutput = s.UseSourceDirectoryForOutput;
        CustomOutputDirectory = s.CustomOutputDirectory ?? string.Empty;
        MaxParallelJobs = s.MaxParallelJobs;
        MaxRetries = s.MaxRetries;
    }

    public void UpdateEnvironment(FFmpegEnvironmentStatus env)
    {
        IsFFmpegReady = env.IsReady;
        FfmpegPathDisplay = env.FFmpegPath ?? "Không tìm thấy";
        FfprobePathDisplay = env.FFprobePath ?? "Không tìm thấy";
        FfmpegVersionDisplay = env.IsReady ? (env.Version ?? "Ready") : (env.ErrorMessage ?? "Not Found");
        DetectedEncoders.Clear();
        foreach (var e in env.Encoders) DetectedEncoders.Add(e);
    }

    partial void OnSelectedThemeChanged(ThemePreference value) => ThemeAndLocalizationManager.ApplyTheme(value);
    partial void OnSelectedLanguageChanged(LanguagePreference value) => ThemeAndLocalizationManager.ApplyLanguage(value);

    [RelayCommand]
    private void BrowseFFmpegDirectory()
    {
        var dialog = new OpenFolderDialog { Title = "Chọn thư mục chứa ffmpeg.exe và ffprobe.exe" };
        if (dialog.ShowDialog() == true)
        {
            CustomFFmpegDirectory = dialog.FolderName;
        }
    }

    [RelayCommand]
    private void BrowseDefaultOutputDirectory()
    {
        var dialog = new OpenFolderDialog { Title = "Chọn thư mục xuất video mặc định" };
        if (dialog.ShowDialog() == true)
        {
            CustomOutputDirectory = dialog.FolderName;
            UseSourceDirectoryForOutput = false;
        }
    }

    [RelayCommand]
    private async Task ReprobeFFmpegAsync()
    {
        IsProbing = true;
        StatusBanner = "Đang kiểm tra FFmpeg và xác minh các bộ mã hóa phần cứng...";
        try
        {
            var env = await _encoderDetection.DetectEnvironmentAsync(
                string.IsNullOrWhiteSpace(CustomFFmpegDirectory) ? null : CustomFFmpegDirectory,
                forceRefresh: true);
            UpdateEnvironment(env);
            EnvironmentRefreshed?.Invoke(env);
            StatusBanner = env.IsReady ? "Đã xác minh FFmpeg và phần cứng thành công." : (env.ErrorMessage ?? "Không tìm thấy FFmpeg.");
        }
        finally
        {
            IsProbing = false;
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var updated = new AppSettings
        {
            Theme = SelectedTheme,
            Language = SelectedLanguage,
            CustomFFmpegDirectory = string.IsNullOrWhiteSpace(CustomFFmpegDirectory) ? null : CustomFFmpegDirectory.Trim(),
            DefaultHardwarePreference = DefaultHardware,
            UseSourceDirectoryForOutput = UseSourceDirectoryForOutput,
            CustomOutputDirectory = string.IsNullOrWhiteSpace(CustomOutputDirectory) ? null : CustomOutputDirectory.Trim(),
            MaxParallelJobs = Math.Clamp(MaxParallelJobs, 1, 4),
            MaxRetries = Math.Clamp(MaxRetries, 1, 5)
        };

        await _settingsService.SaveAsync(updated);
        ThemeAndLocalizationManager.ApplyTheme(updated.Theme);
        ThemeAndLocalizationManager.ApplyLanguage(updated.Language);
        StatusBanner = "Đã lưu cài đặt.";
    }

    [RelayCommand]
    private void OpenFFmpegWebsite() => _shellService.OpenUrl("https://www.gyan.dev/ffmpeg/builds/");
}
