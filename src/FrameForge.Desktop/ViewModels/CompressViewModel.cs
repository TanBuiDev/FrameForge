using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Planning;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using Microsoft.Win32;

namespace FrameForge.Desktop.ViewModels;

public sealed partial class CompressViewModel : ObservableObject
{
    private readonly IFFprobeService _ffprobeService;
    private readonly IThumbnailService _thumbnailService;
    private readonly PresetService _presetService;
    private readonly SettingsService _settingsService;
    private readonly CompressionPlanner _planner;
    private readonly JobExecutionService _executionService;
    private readonly QueueManager _queueManager;
    private readonly IShellService _shellService;

    private FFmpegEnvironmentStatus _environment = new();
    private CancellationTokenSource? _activeCts;

    public ObservableCollection<CompressionPreset> Presets { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public ObservableCollection<string> Recommendations { get; } = [];

    public IReadOnlyList<CompressionMode> CompressionModes { get; } = Enum.GetValues<CompressionMode>();
    public IReadOnlyList<HardwarePreference> HardwareOptions { get; } = Enum.GetValues<HardwarePreference>();
    public IReadOnlyList<OutputContainer> Containers { get; } = Enum.GetValues<OutputContainer>();
    public IReadOnlyList<VideoCodecChoice> VideoCodecs { get; } = [VideoCodecChoice.H264, VideoCodecChoice.H265, VideoCodecChoice.Av1];
    public IReadOnlyList<string> EncoderPresets { get; } = ["ultrafast", "veryfast", "fast", "medium", "slow", "slower"];
    public IReadOnlyList<string> FpsOptions { get; } = ["Giữ FPS gốc", "10 FPS", "15 FPS", "24 FPS", "30 FPS", "60 FPS"];
    public IReadOnlyList<string> ResolutionOptions { get; } = ["Giữ độ phân giải gốc", "1080p (1920px)", "720p (1280px)", "1440p (2560px)"];

    [ObservableProperty] private MediaInfo? _sourceMedia;
    [ObservableProperty] private CompressionPreset? _selectedPreset;
    [ObservableProperty] private string _targetSizeChip = "20";
    [ObservableProperty] private double _customTargetMb = 19.0;
    [ObservableProperty] private bool _isCustomTargetSelected;
    [ObservableProperty] private bool _keepAudio;
    [ObservableProperty] private string _selectedFpsOption = "15 FPS";
    [ObservableProperty] private string _selectedResolutionOption = "Giữ độ phân giải gốc";
    [ObservableProperty] private HardwarePreference _selectedHardware = HardwarePreference.Auto;
    [ObservableProperty] private string _customOutputFolder = string.Empty;

    // Advanced Settings
    [ObservableProperty] private CompressionMode _selectedMode = CompressionMode.TargetFileSize;
    [ObservableProperty] private OutputContainer _selectedContainer = OutputContainer.Mp4;
    [ObservableProperty] private VideoCodecChoice _selectedVideoCodec = VideoCodecChoice.H264;
    [ObservableProperty] private string _selectedEncoderPreset = "medium";
    [ObservableProperty] private int _crf = 22;
    [ObservableProperty] private int _customVideoBitrateKbps = 2000;
    [ObservableProperty] private int _audioBitrateKbps = 64;
    [ObservableProperty] private string _pixelFormat = "yuv420p";
    [ObservableProperty] private bool _preferTwoPass = true;
    [ObservableProperty] private bool _optimizeForScreenText = true;
    [ObservableProperty] private string _newPresetName = string.Empty;

    // Pre-flight & runtime state
    [ObservableProperty] private string _planSummaryText = "Kéo thả video để xem ước tính dung lượng và thông số nén.";
    [ObservableProperty] private bool _isAnalyzing;
    [ObservableProperty] private bool _isProcessing;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressStatusText = string.Empty;
    [ObservableProperty] private string _progressMetricsText = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private JobExecutionResult? _lastResult;

    public CompressViewModel(
        IFFprobeService ffprobeService,
        IThumbnailService thumbnailService,
        PresetService presetService,
        SettingsService settingsService,
        CompressionPlanner planner,
        JobExecutionService executionService,
        QueueManager queueManager,
        IShellService shellService)
    {
        _ffprobeService = ffprobeService;
        _thumbnailService = thumbnailService;
        _presetService = presetService;
        _settingsService = settingsService;
        _planner = planner;
        _executionService = executionService;
        _queueManager = queueManager;
        _shellService = shellService;
    }

    public async Task InitializeAsync()
    {
        var allPresets = await _presetService.GetAllAsync();
        Presets.Clear();
        foreach (var p in allPresets) Presets.Add(p);

        var settings = await _settingsService.LoadAsync();
        SelectedPreset = Presets.FirstOrDefault(p => p.Id == settings.DefaultPresetId)
                         ?? Presets.FirstOrDefault(p => p.Id == BuiltInPresets.AntigravityUnder20MbId)
                         ?? Presets.FirstOrDefault();
    }

    public void UpdateEnvironment(FFmpegEnvironmentStatus env)
    {
        _environment = env;
        RecalculatePreview();
    }

    partial void OnSelectedPresetChanged(CompressionPreset? value)
    {
        if (value is null) return;
        SelectedMode = value.Mode;
        SelectedContainer = value.Container;
        SelectedVideoCodec = value.VideoCodec == VideoCodecChoice.Copy ? VideoCodecChoice.H264 : value.VideoCodec;
        SelectedEncoderPreset = value.EncoderPreset;
        Crf = value.Crf ?? 22;
        CustomVideoBitrateKbps = value.CustomVideoBitrateKbps ?? 2000;
        KeepAudio = !value.StripAudio;
        AudioBitrateKbps = value.AudioBitrateKbps;
        PixelFormat = value.PixelFormat;
        PreferTwoPass = value.PreferTwoPass;
        OptimizeForScreenText = value.OptimizeForScreenText;
        SelectedHardware = value.HardwarePreference;

        SelectedFpsOption = value.TargetFps switch
        {
            10 => "10 FPS",
            15 => "15 FPS",
            24 => "24 FPS",
            30 => "30 FPS",
            60 => "60 FPS",
            _ => "Giữ FPS gốc"
        };

        SelectedResolutionOption = value.MaxWidth switch
        {
            1920 => "1080p (1920px)",
            1280 => "720p (1280px)",
            2560 => "1440p (2560px)",
            _ => "Giữ độ phân giải gốc"
        };

        if (value.HardLimitBytes.HasValue)
        {
            long mb = value.HardLimitBytes.Value / 1_000_000L;
            TargetSizeChip = mb is 10 or 20 or 25 or 50 or 100 ? mb.ToString() : "Custom";
            IsCustomTargetSelected = TargetSizeChip == "Custom";
            CustomTargetMb = Math.Round((value.TargetBytes ?? value.HardLimitBytes.Value) / 1_000_000.0, 1);
        }

        RecalculatePreview();
    }

    partial void OnTargetSizeChipChanged(string value)
    {
        IsCustomTargetSelected = value == "Custom";
        if (SelectedMode != CompressionMode.TargetFileSize)
            SelectedMode = CompressionMode.TargetFileSize;
        RecalculatePreview();
    }

    partial void OnCustomTargetMbChanged(double value) => RecalculatePreview();
    partial void OnKeepAudioChanged(bool value) => RecalculatePreview();
    partial void OnSelectedFpsOptionChanged(string value) => RecalculatePreview();
    partial void OnSelectedResolutionOptionChanged(string value) => RecalculatePreview();
    partial void OnSelectedHardwareChanged(HardwarePreference value) => RecalculatePreview();
    partial void OnSelectedModeChanged(CompressionMode value) => RecalculatePreview();
    partial void OnSelectedContainerChanged(OutputContainer value) => RecalculatePreview();
    partial void OnSelectedVideoCodecChanged(VideoCodecChoice value) => RecalculatePreview();
    partial void OnCrfChanged(int value) => RecalculatePreview();
    partial void OnAudioBitrateKbpsChanged(int value) => RecalculatePreview();

    [RelayCommand]
    private void SelectTargetChip(string chip)
    {
        TargetSizeChip = chip;
    }

    [RelayCommand]
    private async Task BrowseFilesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Video Files|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v|All Files|*.*"
        };

        if (dialog.ShowDialog() == true && dialog.FileNames.Length > 0)
        {
            await LoadDroppedFilesAsync(dialog.FileNames);
        }
    }

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Chọn thư mục lưu video đầu ra"
        };
        if (dialog.ShowDialog() == true)
        {
            CustomOutputFolder = dialog.FolderName;
        }
    }

    [RelayCommand]
    private void ClearOutputFolder() => CustomOutputFolder = string.Empty;

    public async Task LoadDroppedFilesAsync(IReadOnlyList<string> paths)
    {
        var validPaths = paths.Where(File.Exists).ToList();
        if (validPaths.Count == 0) return;

        ErrorMessage = string.Empty;
        LastResult = null;

        if (!_environment.IsReady || string.IsNullOrWhiteSpace(_environment.FFprobePath))
        {
            ErrorMessage = "Chưa tìm thấy FFmpeg/FFprobe. Vui lòng kiểm tra trong mục Cài đặt.";
            return;
        }

        // Load first file into inspector; if multiple files dropped, add the remaining ones to the Queue automatically
        IsAnalyzing = true;
        try
        {
            var info = await _ffprobeService.ProbeAsync(validPaths[0], _environment.FFprobePath);
            string? thumb = !string.IsNullOrWhiteSpace(_environment.FFmpegPath)
                ? await _thumbnailService.GenerateThumbnailAsync(validPaths[0], info.Duration, _environment.FFmpegPath)
                : null;
            SourceMedia = info with { ThumbnailPath = thumb };
            RecalculatePreview();

            if (validPaths.Count > 1)
            {
                var activePreset = BuildEffectivePreset();
                string? outDir = string.IsNullOrWhiteSpace(CustomOutputFolder) ? null : CustomOutputFolder;
                for (int i = 1; i < validPaths.Count; i++)
                {
                    _queueManager.Enqueue(validPaths[i], activePreset, null, outDir);
                }
                Warnings.Add($"Đã thêm {validPaths.Count - 1} video còn lại vào Hàng đợi xử lý.");
            }
        }
        catch (Exception ex)
        {
            SourceMedia = null;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsAnalyzing = false;
        }
    }

    [RelayCommand]
    private async Task StartCompressionAsync()
    {
        if (SourceMedia is null || IsProcessing) return;

        ErrorMessage = string.Empty;
        LastResult = null;
        IsProcessing = true;
        ProgressPercent = 0;
        ProgressStatusText = "Đang chuẩn bị nén...";
        ProgressMetricsText = string.Empty;

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            var preset = BuildEffectivePreset();
            var settings = await _settingsService.LoadAsync();
            string? outDir = string.IsNullOrWhiteSpace(CustomOutputFolder) ? null : CustomOutputFolder;

            var progress = new Progress<EncodingProgress>(p =>
            {
                ProgressPercent = p.Percentage;
                string passLabel = p.TotalPasses > 1 ? $"Pass {p.PassNumber}/{p.TotalPasses}" : "1-Pass";
                string eta = p.EstimatedRemaining.HasValue ? $" • Còn lại ~{p.EstimatedRemaining.Value:mm\\:ss}" : "";
                string size = p.CurrentOutputBytes > 0 ? $" • {p.CurrentOutputBytes / 1_000_000.0:F1} MB" : "";
                ProgressMetricsText = $"{passLabel} • {p.Percentage:F1}% • Đã chạy {p.Elapsed:mm\\:ss}{eta} • {p.Speed:F2}x • {p.EncodingFps:F0} fps{size} • {p.EncoderName}";
            });

            var result = await _executionService.ExecuteAsync(
                SourceMedia.FilePath,
                preset,
                settings,
                SourceMedia,
                outDir,
                progress,
                (_, msg) =>
                {
                    if (!string.IsNullOrWhiteSpace(msg))
                        System.Windows.Application.Current?.Dispatcher.Invoke(() => ProgressStatusText = msg);
                },
                _activeCts.Token);

            if (result.FinalStatus == JobStatus.Completed)
            {
                LastResult = result;
                ProgressPercent = 100;
                ProgressStatusText = "Hoàn thành và đã xác minh tệp đầu ra!";
            }
            else if (result.FinalStatus == JobStatus.Cancelled)
            {
                ProgressStatusText = "Đã hủy nén.";
            }
            else
            {
                ErrorMessage = result.ErrorMessage ?? "Nén thất bại.";
                ProgressStatusText = "Thất bại.";
            }
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        try { _activeCts?.Cancel(); } catch { }
    }

    [RelayCommand]
    private void AddCurrentToQueue()
    {
        if (SourceMedia is null) return;
        var preset = BuildEffectivePreset();
        string? outDir = string.IsNullOrWhiteSpace(CustomOutputFolder) ? null : CustomOutputFolder;
        _queueManager.Enqueue(SourceMedia.FilePath, preset, SourceMedia, outDir);
        ProgressStatusText = $"Đã thêm '{SourceMedia.FileName}' vào Hàng đợi.";
    }

    [RelayCommand]
    private async Task SaveAsCustomPresetAsync()
    {
        string name = string.IsNullOrWhiteSpace(NewPresetName)
            ? $"Custom {DateTime.Now:HHmm}"
            : NewPresetName.Trim();

        var custom = BuildEffectivePreset() with
        {
            Id = $"custom-{Guid.NewGuid():N}",
            Name = name,
            Description = "Preset cá nhân do người dùng lưu.",
            IsBuiltIn = false
        };

        var saved = await _presetService.SaveCustomPresetAsync(custom);
        Presets.Add(saved);
        SelectedPreset = saved;
        NewPresetName = string.Empty;
    }

    [RelayCommand]
    private async Task DeleteSelectedPresetAsync()
    {
        if (SelectedPreset is null || SelectedPreset.IsBuiltIn) return;
        var toDelete = SelectedPreset;
        if (await _presetService.DeleteCustomPresetAsync(toDelete.Id))
        {
            Presets.Remove(toDelete);
            SelectedPreset = Presets.FirstOrDefault();
        }
    }

    [RelayCommand]
    private void OpenResultVideo()
    {
        if (!string.IsNullOrWhiteSpace(LastResult?.OutputFilePath))
            _shellService.OpenFile(LastResult.OutputFilePath);
    }

    [RelayCommand]
    private void OpenResultFolder()
    {
        if (!string.IsNullOrWhiteSpace(LastResult?.OutputFilePath))
            _shellService.OpenFolderAndSelectFile(LastResult.OutputFilePath);
    }

    public CompressionPreset BuildEffectivePreset()
    {
        var (hardLimit, targetBytes) = ResolveTargetBytes();
        double? fps = SelectedFpsOption switch
        {
            "10 FPS" => 10,
            "15 FPS" => 15,
            "24 FPS" => 24,
            "30 FPS" => 30,
            "60 FPS" => 60,
            _ => null
        };

        int? maxW = SelectedResolutionOption switch
        {
            "1080p (1920px)" => 1920,
            "720p (1280px)" => 1280,
            "1440p (2560px)" => 2560,
            _ => null
        };

        return new CompressionPreset
        {
            Id = SelectedPreset?.Id ?? "custom",
            Name = SelectedPreset?.Name ?? "Custom",
            Description = SelectedPreset?.Description ?? string.Empty,
            IsBuiltIn = SelectedPreset?.IsBuiltIn ?? false,
            Mode = SelectedMode,
            HardLimitBytes = SelectedMode == CompressionMode.TargetFileSize ? hardLimit : null,
            TargetBytes = SelectedMode == CompressionMode.TargetFileSize ? targetBytes : null,
            Container = SelectedContainer,
            VideoCodec = SelectedVideoCodec,
            PixelFormat = PixelFormat,
            EncoderPreset = SelectedEncoderPreset,
            Crf = Crf,
            CustomVideoBitrateKbps = CustomVideoBitrateKbps,
            TargetFps = fps,
            MaxWidth = maxW,
            MaxHeight = maxW,
            StripAudio = !KeepAudio,
            AudioCodec = SelectedContainer == OutputContainer.WebM ? AudioCodecChoice.Opus : AudioCodecChoice.Aac,
            AudioBitrateKbps = AudioBitrateKbps,
            HardwarePreference = SelectedHardware,
            PreferTwoPass = PreferTwoPass,
            OptimizeForScreenText = OptimizeForScreenText,
            OutputSuffix = SelectedPreset?.OutputSuffix ?? "_compressed"
        };
    }

    private (long HardLimitBytes, long TargetBytes) ResolveTargetBytes()
    {
        if (TargetSizeChip == "Custom")
        {
            long hard = (long)Math.Max(1_000_000, CustomTargetMb * 1_000_000.0);
            long target = (long)(hard * 0.95);
            return (hard, target);
        }

        long limitMb = long.TryParse(TargetSizeChip, out long parsed) ? parsed : 20;
        long hardBytes = limitMb * 1_000_000L;
        long targetBytes = (long)(hardBytes * 0.95);
        return (hardBytes, targetBytes);
    }

    private void RecalculatePreview()
    {
        Warnings.Clear();
        Recommendations.Clear();

        if (SourceMedia is null)
        {
            PlanSummaryText = "Kéo thả video để xem ước tính dung lượng và thông số nén.";
            return;
        }

        var preset = BuildEffectivePreset();
        var compat = CompatibilityChecker.Check(preset.Container, preset.VideoCodec, preset.StripAudio ? AudioCodecChoice.None : preset.AudioCodec, SourceMedia);
        if (!compat.IsCompatible && !string.IsNullOrWhiteSpace(compat.Message))
        {
            Warnings.Add(compat.Message);
        }

        var plan = _planner.CreatePlan(SourceMedia, preset, _environment, new AppSettings());
        foreach (var w in plan.Warnings) Warnings.Add(w);
        foreach (var r in plan.Recommendations) Recommendations.Add(r);

        if (plan.Mode == CompressionMode.TargetFileSize && plan.HardLimitBytes.HasValue && plan.VideoBitrateBps.HasValue)
        {
            PlanSummaryText = $"Mục tiêu: < {plan.HardLimitBytes.Value / 1_000_000.0:F0} MB (đích ~{plan.TargetBytes!.Value / 1_000_000.0:F1} MB) • Encoder: {plan.VideoEncoder}{(plan.UseTwoPass ? " (Two-Pass)" : "")} • Bitrate video: ~{plan.VideoBitrateBps.Value / 1000} kbps • Đầu ra: {plan.OutputWidth}×{plan.OutputHeight}";
        }
        else
        {
            PlanSummaryText = $"Chế độ {plan.Mode} • Encoder: {plan.VideoEncoder} • CRF: {plan.Crf?.ToString() ?? "Bitrate"} • Đầu ra: {plan.OutputWidth}×{plan.OutputHeight}";
        }
    }
}
