using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Desktop.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IEncoderDetectionService _encoderDetection;
    private readonly SettingsService _settingsService;
    private readonly QueueManager _queueManager;
    private readonly ITempFileManager _tempFileManager;

    public CompressViewModel CompressVm { get; }
    public CutSplitViewModel CutSplitVm { get; }
    public ConvertViewModel ConvertVm { get; }
    public QueueViewModel QueueVm { get; }
    public HistoryViewModel HistoryVm { get; }
    public SettingsViewModel SettingsVm { get; }

    [ObservableProperty] private ObservableObject _currentViewModel;
    [ObservableProperty] private string _selectedNav = "Compress";
    [ObservableProperty] private bool _isSidebarExpanded = true;
    [ObservableProperty] private double _sidebarWidth = 216;
    [ObservableProperty] private bool _isFFmpegReady;
    [ObservableProperty] private string _ffmpegVersionText = "Đang kiểm tra FFmpeg...";
    [ObservableProperty] private string _hardwareSummaryText = string.Empty;
    [ObservableProperty] private int _pendingQueueCount;
    [ObservableProperty] private ThemePreference _activeTheme = ThemePreference.System;
    [ObservableProperty] private LanguagePreference _activeLanguage = LanguagePreference.Vietnamese;

    public bool IsLightTheme => ActiveTheme == ThemePreference.Light;
    public bool IsDarkTheme => ActiveTheme == ThemePreference.Dark;
    public bool IsSystemTheme => ActiveTheme == ThemePreference.System;
    public string LanguageBadgeText => ActiveLanguage == LanguagePreference.English ? "EN" : "VI";
    public bool ShowDecorativeLayers => !ThemeAndLocalizationManager.IsHighContrast;

    public bool IsCompressNav => SelectedNav == "Compress";
    public bool IsCutSplitNav => SelectedNav == "CutSplit";
    public bool IsConvertNav => SelectedNav == "Convert";
    public bool IsQueueNav => SelectedNav == "Queue";
    public bool IsHistoryNav => SelectedNav == "History";
    public bool IsSettingsNav => SelectedNav == "Settings";

    public MainViewModel(
        IEncoderDetectionService encoderDetection,
        SettingsService settingsService,
        QueueManager queueManager,
        ITempFileManager tempFileManager,
        CompressViewModel compressVm,
        CutSplitViewModel cutSplitVm,
        ConvertViewModel convertVm,
        QueueViewModel queueVm,
        HistoryViewModel historyVm,
        SettingsViewModel settingsVm)
    {
        _encoderDetection = encoderDetection;
        _settingsService = settingsService;
        _queueManager = queueManager;
        _tempFileManager = tempFileManager;

        CompressVm = compressVm;
        CutSplitVm = cutSplitVm;
        ConvertVm = convertVm;
        QueueVm = queueVm;
        HistoryVm = historyVm;
        SettingsVm = settingsVm;
        _currentViewModel = compressVm;

        _queueManager.QueueChanged += RefreshQueueBadge;
        _queueManager.JobUpdated += _ => RefreshQueueBadge();
        SettingsVm.EnvironmentRefreshed += OnEnvironmentRefreshed;
    }

    public bool HasActiveWork => CompressVm.IsProcessing || CutSplitVm.IsProcessing || ConvertVm.IsProcessing || _queueManager.HasActiveJobs;

    public void CancelAllActiveWork()
    {
        CompressVm.CancelCommand.Execute(null);
        CutSplitVm.CancelCommand.Execute(null);
        ConvertVm.CancelCommand.Execute(null);
        _queueManager.CancelAll();
    }

    partial void OnSelectedNavChanged(string value)
    {
        OnPropertyChanged(nameof(IsCompressNav));
        OnPropertyChanged(nameof(IsCutSplitNav));
        OnPropertyChanged(nameof(IsConvertNav));
        OnPropertyChanged(nameof(IsQueueNav));
        OnPropertyChanged(nameof(IsHistoryNav));
        OnPropertyChanged(nameof(IsSettingsNav));
    }

    partial void OnActiveThemeChanged(ThemePreference value)
    {
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsSystemTheme));
    }

    partial void OnActiveLanguageChanged(LanguagePreference value)
    {
        OnPropertyChanged(nameof(LanguageBadgeText));
    }

    public async Task InitializeAsync()
    {
        _tempFileManager.CleanupStaleTempFiles();
        var settings = await _settingsService.LoadAsync();
        ActiveTheme = settings.Theme;
        ActiveLanguage = settings.Language;
        ThemeAndLocalizationManager.ApplyTheme(settings.Theme);
        ThemeAndLocalizationManager.ApplyLanguage(settings.Language);

        await CompressVm.InitializeAsync();
        await CutSplitVm.InitializeAsync();
        await SettingsVm.LoadAsync();
        await HistoryVm.RefreshAsync();

        var env = await _encoderDetection.DetectEnvironmentAsync(settings.CustomFFmpegDirectory);
        OnEnvironmentRefreshed(env);
        RefreshQueueBadge();
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarExpanded = !IsSidebarExpanded;
        SidebarWidth = IsSidebarExpanded ? 216 : 64;
    }

    [RelayCommand]
    private async Task SetThemeAsync(string themeName)
    {
        if (!Enum.TryParse<ThemePreference>(themeName, out var pref)) return;
        ActiveTheme = pref;
        SettingsVm.SelectedTheme = pref;
        ThemeAndLocalizationManager.ApplyTheme(pref);

        var current = await _settingsService.LoadAsync();
        await _settingsService.SaveAsync(current with { Theme = pref });
    }

    [RelayCommand]
    private async Task ToggleLanguageAsync()
    {
        var next = ActiveLanguage == LanguagePreference.Vietnamese
            ? LanguagePreference.English
            : LanguagePreference.Vietnamese;

        ActiveLanguage = next;
        SettingsVm.SelectedLanguage = next;
        ThemeAndLocalizationManager.ApplyLanguage(next);

        var current = await _settingsService.LoadAsync();
        await _settingsService.SaveAsync(current with { Language = next });
    }

    private void OnEnvironmentRefreshed(FFmpegEnvironmentStatus env)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            IsFFmpegReady = env.IsReady;
            FfmpegVersionText = env.IsReady ? $"FFmpeg {env.Version}" : "Chưa tìm thấy FFmpeg";
            var hwList = env.Encoders
                .Where(e => e.IsAvailable && e.Hardware != HardwarePreference.Cpu)
                .Select(e => e.Hardware.ToString())
                .Distinct()
                .ToList();
            HardwareSummaryText = env.IsReady
                ? (hwList.Count > 0 ? $"GPU: {string.Join(", ", hwList)}" : "CPU Software")
                : "Mở Cài đặt để cấu hình";
            CompressVm.UpdateEnvironment(env);
            CutSplitVm.UpdateEnvironment(env);
            ConvertVm.UpdateEnvironment(env);
            SettingsVm.UpdateEnvironment(env);
        });
    }

    private void RefreshQueueBadge()
    {
        var count = _queueManager.GetSnapshot().Count(j =>
            j.Status is JobStatus.Pending
                     or JobStatus.Analyzing
                     or JobStatus.Compressing
                     or JobStatus.Validating
                     or JobStatus.Retrying);
        System.Windows.Application.Current?.Dispatcher.Invoke(() => PendingQueueCount = count);
    }

    [RelayCommand]
    private async Task NavigateAsync(string destination)
    {
        SelectedNav = destination;
        CurrentViewModel = destination switch
        {
            "CutSplit" => CutSplitVm,
            "Convert" => ConvertVm,
            "Queue" => QueueVm,
            "History" => HistoryVm,
            "Settings" => SettingsVm,
            _ => CompressVm
        };

        if (destination == "History")
            await HistoryVm.RefreshAsync();
        else if (destination == "Queue")
            QueueVm.SyncFromManager();
    }
}
