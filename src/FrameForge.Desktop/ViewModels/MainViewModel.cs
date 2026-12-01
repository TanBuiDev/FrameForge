using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Desktop.Services;
using FrameForge.Domain.Entities;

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
    [ObservableProperty] private bool _isFFmpegReady;
    [ObservableProperty] private string _ffmpegVersionText = "Đang kiểm tra FFmpeg...";
    [ObservableProperty] private string _hardwareSummaryText = string.Empty;
    [ObservableProperty] private int _pendingQueueCount;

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

    public async Task InitializeAsync()
    {
        _tempFileManager.CleanupStaleTempFiles();
        var settings = await _settingsService.LoadAsync();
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

    private void OnEnvironmentRefreshed(FFmpegEnvironmentStatus env)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            IsFFmpegReady = env.IsReady;
            FfmpegVersionText = env.IsReady ? $"FFmpeg {env.Version}" : "Chưa tìm thấy FFmpeg";
            var hwList = env.Encoders
                .Where(e => e.IsAvailable && e.Hardware != Domain.Enums.HardwarePreference.Cpu)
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
            j.Status is Domain.Enums.JobStatus.Pending
                     or Domain.Enums.JobStatus.Analyzing
                     or Domain.Enums.JobStatus.Compressing
                     or Domain.Enums.JobStatus.Validating
                     or Domain.Enums.JobStatus.Retrying);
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
