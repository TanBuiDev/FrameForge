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

public sealed partial class ConvertViewModel : ObservableObject
{
    private readonly IFFprobeService _ffprobeService;
    private readonly JobExecutionService _executionService;
    private readonly SettingsService _settingsService;
    private readonly IShellService _shellService;

    private FFmpegEnvironmentStatus _environment = new();
    private CancellationTokenSource? _cts;

    public IReadOnlyList<OutputContainer> Containers { get; } = Enum.GetValues<OutputContainer>();
    public IReadOnlyList<VideoCodecChoice> VideoCodecs { get; } = Enum.GetValues<VideoCodecChoice>();
    public IReadOnlyList<AudioCodecChoice> AudioCodecs { get; } = Enum.GetValues<AudioCodecChoice>();

    [ObservableProperty] private MediaInfo? _sourceMedia;
    [ObservableProperty] private OutputContainer _selectedContainer = OutputContainer.Mp4;
    [ObservableProperty] private VideoCodecChoice _selectedVideoCodec = VideoCodecChoice.Copy;
    [ObservableProperty] private AudioCodecChoice _selectedAudioCodec = AudioCodecChoice.Copy;
    [ObservableProperty] private bool _canFastRemux;
    [ObservableProperty] private bool _isCompatible = true;
    [ObservableProperty] private string _compatibilityMessage = string.Empty;
    [ObservableProperty] private bool _isProcessing;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private JobExecutionResult? _lastResult;

    public ConvertViewModel(
        IFFprobeService ffprobeService,
        JobExecutionService executionService,
        SettingsService settingsService,
        IShellService shellService)
    {
        _ffprobeService = ffprobeService;
        _executionService = executionService;
        _settingsService = settingsService;
        _shellService = shellService;
    }

    public void UpdateEnvironment(FFmpegEnvironmentStatus env) => _environment = env;

    partial void OnSelectedContainerChanged(OutputContainer value) => CheckCompatibility();
    partial void OnSelectedVideoCodecChanged(VideoCodecChoice value) => CheckCompatibility();
    partial void OnSelectedAudioCodecChanged(AudioCodecChoice value) => CheckCompatibility();

    [RelayCommand]
    private async Task BrowseFileAsync()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Video Files|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v|All Files|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            await LoadFileAsync(dialog.FileName);
        }
    }

    public async Task LoadFileAsync(string path)
    {
        if (!_environment.IsReady || string.IsNullOrWhiteSpace(_environment.FFprobePath)) return;
        try
        {
            SourceMedia = await _ffprobeService.ProbeAsync(path, _environment.FFprobePath);
            LastResult = null;
            CheckCompatibility();
            if (CanFastRemux)
            {
                SelectedVideoCodec = VideoCodecChoice.Copy;
                SelectedAudioCodec = SourceMedia.HasAudio ? AudioCodecChoice.Copy : AudioCodecChoice.None;
            }
            else
            {
                SelectedVideoCodec = SelectedContainer == OutputContainer.WebM ? VideoCodecChoice.Av1 : VideoCodecChoice.H264;
                SelectedAudioCodec = SelectedContainer == OutputContainer.WebM ? AudioCodecChoice.Opus : AudioCodecChoice.Aac;
            }
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    private void CheckCompatibility()
    {
        var check = CompatibilityChecker.Check(SelectedContainer, SelectedVideoCodec, SelectedAudioCodec, SourceMedia);
        IsCompatible = check.IsCompatible;
        CanFastRemux = check.CanStreamCopy;
        CompatibilityMessage = !check.IsCompatible
            ? (check.Message ?? "Tổ hợp định dạng và codec không tương thích.")
            : (check.CanStreamCopy
                ? "Hỗ trợ Remux siêu nhanh (Stream Copy) — không cần encode lại, giữ 100% chất lượng gốc."
                : "Sẽ thực hiện mã hóa lại sang định dạng đích.");
    }

    [RelayCommand]
    private async Task StartConvertAsync()
    {
        if (SourceMedia is null || !IsCompatible || IsProcessing) return;

        IsProcessing = true;
        ProgressPercent = 0;
        LastResult = null;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            var settings = await _settingsService.LoadAsync();
            var preset = new CompressionPreset
            {
                Id = "convert-job",
                Name = $"Convert to {SelectedContainer}",
                Mode = CompressionMode.ConstantQuality,
                Container = SelectedContainer,
                VideoCodec = SelectedVideoCodec,
                AudioCodec = SelectedAudioCodec,
                StripAudio = SelectedAudioCodec == AudioCodecChoice.None,
                Crf = 22,
                EncoderPreset = "medium",
                OutputSuffix = "_converted"
            };

            var progress = new Progress<EncodingProgress>(p => ProgressPercent = p.Percentage);
            var res = await _executionService.ExecuteAsync(
                SourceMedia.FilePath, preset, settings, SourceMedia, null, progress,
                (_, msg) =>
                {
                    if (!string.IsNullOrWhiteSpace(msg))
                        System.Windows.Application.Current?.Dispatcher.Invoke(() => StatusText = msg);
                },
                _cts.Token);

            LastResult = res.FinalStatus == JobStatus.Completed ? res : null;
            StatusText = res.FinalStatus == JobStatus.Completed
                ? $"Chuyển đổi hoàn tất: {Path.GetFileName(res.OutputFilePath)}"
                : (res.ErrorMessage ?? "Chuyển đổi thất bại.");
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        try { _cts?.Cancel(); } catch { }
    }

    [RelayCommand]
    private void OpenOutput()
    {
        if (!string.IsNullOrWhiteSpace(LastResult?.OutputFilePath))
            _shellService.OpenFile(LastResult.OutputFilePath);
    }

    [RelayCommand]
    private void OpenOutputFolder()
    {
        if (!string.IsNullOrWhiteSpace(LastResult?.OutputFilePath))
            _shellService.OpenFolderAndSelectFile(LastResult.OutputFilePath);
    }
}
