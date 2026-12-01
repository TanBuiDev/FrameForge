using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Editing;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using Microsoft.Win32;

namespace FrameForge.Desktop.ViewModels;

public sealed partial class SegmentRowVm : ObservableObject
{
    public Guid Id { get; init; }
    [ObservableProperty] private int _index;
    [ObservableProperty] private string _label = string.Empty;
    [ObservableProperty] private long _startTicks;
    [ObservableProperty] private long _endTicks;
    [ObservableProperty] private bool _isSelected = true;
    [ObservableProperty] private bool _isMarker;
    [ObservableProperty] private string _estimatedSizeText = "—";
    [ObservableProperty] private string _modeText = string.Empty;
    [ObservableProperty] private string _warningText = string.Empty;

    public string StartText => TimeSpan.FromTicks(StartTicks).ToString(@"hh\:mm\:ss\.fff");
    public string EndText => IsMarker ? "Marker" : TimeSpan.FromTicks(EndTicks).ToString(@"hh\:mm\:ss\.fff");
    public string DurationText => IsMarker ? "00:00" : TimeSpan.FromTicks(Math.Max(0, EndTicks - StartTicks)).ToString(@"hh\:mm\:ss\.fff");

    public SegmentRange ToDomain() => new()
    {
        Id = Id,
        StartTicks = StartTicks,
        EndTicks = EndTicks,
        Label = Label,
        Selected = IsSelected,
        IsMarker = IsMarker
    };
}

public sealed partial class StreamSelectionRowVm : ObservableObject
{
    public int Index { get; init; }
    public string CodecType { get; init; } = string.Empty;
    public string CodecName { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    [ObservableProperty] private bool _isSelected = true;
}

public sealed partial class CutSplitViewModel : ObservableObject
{
    private readonly IEditingProbeService _probeService;
    private readonly IThumbnailService _thumbnailService;
    private readonly IDetectionService _detectionService;
    private readonly SplitExecutionService _splitService;
    private readonly ConcatExecutionService _concatService;
    private readonly PresetService _presetService;
    private readonly SettingsService _settingsService;
    private readonly QueueManager _queueManager;
    private readonly IShellService _shellService;

    private FFmpegEnvironmentStatus _environment = new();
    private DetailedMediaInfo? _detailedInfo;
    private CancellationTokenSource? _activeCts;

    private readonly Stack<List<SegmentRange>> _undoStack = new();
    private readonly Stack<List<SegmentRange>> _redoStack = new();

    public event Action? ReleasePreviewRequested;
    public event Action<string>? LoadPreviewRequested;
    public event Action<TimeSpan>? SeekPreviewRequested;

    public ObservableCollection<SegmentRowVm> Segments { get; } = [];
    public ObservableCollection<StreamSelectionRowVm> Streams { get; } = [];
    public ObservableCollection<CompressionPreset> AvailablePresets { get; } = [];
    public ObservableCollection<SegmentResult> ExportedParts { get; } = [];
    public ObservableCollection<string> ConcatFiles { get; } = [];
    public ObservableCollection<string> PreflightMessages { get; } = [];

    public IReadOnlyList<SplitMethod> SplitMethods { get; } = Enum.GetValues<SplitMethod>();
    public IReadOnlyList<SplitProcessingMode> ProcessingModes { get; } = Enum.GetValues<SplitProcessingMode>();
    public IReadOnlyList<OutputContainer> Containers { get; } = Enum.GetValues<OutputContainer>();

    [ObservableProperty] private MediaInfo? _sourceMedia;
    [ObservableProperty] private string? _previewThumbnailPath;
    [ObservableProperty] private double _durationSeconds = 1;
    [ObservableProperty] private double _playheadSeconds;
    [ObservableProperty] private string _playheadText = "00:00:00.000";
    [ObservableProperty] private string _inTimecode = "00:00:00.000";
    [ObservableProperty] private string _outTimecode = "00:00:10.000";

    // Split & Processing configuration
    [ObservableProperty] private SplitMethod _selectedMethod = SplitMethod.ByFileSize;
    [ObservableProperty] private SplitProcessingMode _selectedProcessingMode = SplitProcessingMode.Smart;
    [ObservableProperty] private string _sizePresetChip = "20";
    [ObservableProperty] private double _customMaxMb = 20.0;
    [ObservableProperty] private bool _isCustomSizeSelected;
    [ObservableProperty] private string _durationPerPartText = "00:01:00";
    [ObservableProperty] private int _requestedPartCount = 2;

    public bool IsFileSizeMethod => SelectedMethod == SplitMethod.ByFileSize;
    public bool IsDurationMethod => SelectedMethod == SplitMethod.ByDuration;
    public bool IsCountMethod => SelectedMethod == SplitMethod.ByCount;
    public bool IsDetectionMethod => SelectedMethod is SplitMethod.BySceneChanges or SplitMethod.BySilence or SplitMethod.ByBlackFrames;
    public bool IsManualMethod => SelectedMethod == SplitMethod.Manual;
    public bool IsPresetRelevant => SelectedProcessingMode != SplitProcessingMode.Lossless;
    [ObservableProperty] private OutputContainer _selectedContainer = OutputContainer.Mp4;
    [ObservableProperty] private CompressionPreset? _selectedCompressPreset;
    [ObservableProperty] private string _customOutputFolder = string.Empty;
    [ObservableProperty] private string _outputSuffix = "_part";
    [ObservableProperty] private bool _invertSelection;
    [ObservableProperty] private double _detectionThreshold = 0.35;
    [ObservableProperty] private double _detectionMinDuration = 1.0;

    // Summary & Status
    [ObservableProperty] private string _planSummaryText = "Kéo thả video vào đây để bắt đầu cắt, chia hoặc ghép.";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isProcessing;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressStatusText = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string? _manifestPath;

    // Concat state
    [ObservableProperty] private string _concatOutputName = "merged_output";
    [ObservableProperty] private bool _concatNormalizeIfIncompatible;
    [ObservableProperty] private bool _concatIsCompatible;
    [ObservableProperty] private string _concatStatusText = string.Empty;
    [ObservableProperty] private string? _concatOutputPath;

    public CutSplitViewModel(
        IEditingProbeService probeService,
        IThumbnailService thumbnailService,
        IDetectionService detectionService,
        SplitExecutionService splitService,
        ConcatExecutionService concatService,
        PresetService presetService,
        SettingsService settingsService,
        QueueManager queueManager,
        IShellService shellService)
    {
        _probeService = probeService;
        _thumbnailService = thumbnailService;
        _detectionService = detectionService;
        _splitService = splitService;
        _concatService = concatService;
        _presetService = presetService;
        _settingsService = settingsService;
        _queueManager = queueManager;
        _shellService = shellService;
    }

    public async Task InitializeAsync()
    {
        var all = await _presetService.GetAllAsync();
        AvailablePresets.Clear();
        foreach (var p in all) AvailablePresets.Add(p);
        SelectedCompressPreset = AvailablePresets.FirstOrDefault(p => p.Id == "balanced") ?? AvailablePresets.FirstOrDefault();
    }

    public void UpdateEnvironment(FFmpegEnvironmentStatus env) => _environment = env;

    partial void OnPlayheadSecondsChanged(double value)
    {
        PlayheadText = TimeSpan.FromSeconds(Math.Max(0, value)).ToString(@"hh\:mm\:ss\.fff");
    }

    partial void OnSizePresetChipChanged(string value)
    {
        IsCustomSizeSelected = value == "Custom";
        _ = AutoRefreshPlanIfApplicableAsync();
    }

    partial void OnSelectedMethodChanged(SplitMethod value)
    {
        OnPropertyChanged(nameof(IsFileSizeMethod));
        OnPropertyChanged(nameof(IsDurationMethod));
        OnPropertyChanged(nameof(IsCountMethod));
        OnPropertyChanged(nameof(IsDetectionMethod));
        OnPropertyChanged(nameof(IsManualMethod));
        _ = AutoRefreshPlanIfApplicableAsync();
    }

    partial void OnSelectedProcessingModeChanged(SplitProcessingMode value)
    {
        OnPropertyChanged(nameof(IsPresetRelevant));
        _ = AutoRefreshPlanIfApplicableAsync();
    }

    partial void OnCustomMaxMbChanged(double value) => _ = AutoRefreshPlanIfApplicableAsync();
    partial void OnDurationPerPartTextChanged(string value) => _ = AutoRefreshPlanIfApplicableAsync();
    partial void OnRequestedPartCountChanged(int value) => _ = AutoRefreshPlanIfApplicableAsync();

    private async Task AutoRefreshPlanIfApplicableAsync()
    {
        if (SourceMedia is null || IsBusy || IsProcessing) return;
        if (SelectedMethod is SplitMethod.Manual or SplitMethod.BySceneChanges or SplitMethod.BySilence or SplitMethod.ByBlackFrames)
            return;

        await PreviewPlanAsync();
    }

    [RelayCommand]
    private void SelectSizeChip(string chip) => SizePresetChip = chip;

    [RelayCommand]
    private async Task BrowseSourceAsync()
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

    public async Task LoadDroppedFilesAsync(IReadOnlyList<string> paths)
    {
        var valid = paths.Where(File.Exists).ToList();
        if (valid.Count == 0) return;

        if (valid.Count > 1)
        {
            foreach (var p in valid)
            {
                if (!ConcatFiles.Contains(p)) ConcatFiles.Add(p);
            }
            await RunConcatPreflightAsync();
        }

        await LoadSourceAsync(valid[0]);
    }

    public async Task LoadSourceAsync(string filePath)
    {
        if (!_environment.IsReady || string.IsNullOrWhiteSpace(_environment.FFprobePath))
        {
            ErrorMessage = "Chưa tìm thấy FFmpeg/FFprobe. Vui lòng kiểm tra trong mục Cài đặt.";
            return;
        }

        ReleasePreviewRequested?.Invoke();
        ErrorMessage = string.Empty;
        ExportedParts.Clear();
        ManifestPath = null;
        Segments.Clear();
        Streams.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
        IsBusy = true;

        try
        {
            _detailedInfo = await _probeService.ProbeDetailedAsync(filePath, _environment.FFprobePath);
            string? thumb = !string.IsNullOrWhiteSpace(_environment.FFmpegPath)
                ? await _thumbnailService.GenerateThumbnailAsync(filePath, _detailedInfo.BaseInfo.Duration, _environment.FFmpegPath)
                : null;

            SourceMedia = _detailedInfo.BaseInfo with { ThumbnailPath = thumb };
            PreviewThumbnailPath = thumb;
            DurationSeconds = Math.Max(0.1, SourceMedia.Duration.TotalSeconds);
            PlayheadSeconds = 0;
            InTimecode = "00:00:00.000";
            OutTimecode = SourceMedia.Duration.ToString(@"hh\:mm\:ss\.fff");

            foreach (var s in _detailedInfo.Streams.Where(s => !s.IsAttachedPic))
            {
                string extra = s.CodecType == "video"
                    ? $"{s.Width}×{s.Height}"
                    : (s.CodecType == "audio" ? $"{s.Channels}ch {s.SampleRate}Hz" : (s.Language ?? string.Empty));
                Streams.Add(new StreamSelectionRowVm
                {
                    Index = s.Index,
                    CodecType = s.CodecType,
                    CodecName = s.CodecName,
                    Summary = $"#{s.Index} [{s.CodecType.ToUpperInvariant()}] {s.CodecName} {extra} {s.Title}".Trim(),
                    IsSelected = s.IsDefaultSelected
                });
            }

            // Initialize default single segment covering full duration
            Segments.Add(new SegmentRowVm
            {
                Id = Guid.NewGuid(),
                Index = 1,
                Label = "Part 1",
                StartTicks = 0,
                EndTicks = SourceMedia.Duration.Ticks,
                IsSelected = true
            });

            LoadPreviewRequested?.Invoke(filePath);
            await PreviewPlanAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            SourceMedia = null;
            _detailedInfo = null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SetInFromPlayhead()
    {
        InTimecode = PlayheadText;
    }

    [RelayCommand]
    private void SetOutFromPlayhead()
    {
        OutTimecode = PlayheadText;
    }

    [RelayCommand]
    private void AddManualSegment()
    {
        if (SourceMedia is null) return;
        if (!SegmentPlanner.TryParseTimecode(InTimecode, out var start) || !SegmentPlanner.TryParseTimecode(OutTimecode, out var end))
        {
            ErrorMessage = "Định dạng timecode không hợp lệ (dùng HH:mm:ss.fff hoặc số giây).";
            return;
        }

        if (end <= start || end > SourceMedia.Duration + TimeSpan.FromMilliseconds(50))
        {
            ErrorMessage = "Mốc kết thúc phải lớn hơn mốc bắt đầu và nằm trong thời lượng video.";
            return;
        }

        ErrorMessage = string.Empty;
        PushUndoSnapshot();
        Segments.Add(new SegmentRowVm
        {
            Id = Guid.NewGuid(),
            Index = Segments.Count + 1,
            Label = $"Part {Segments.Count + 1}",
            StartTicks = start.Ticks,
            EndTicks = Math.Min(end.Ticks, SourceMedia.Duration.Ticks),
            IsSelected = true
        });
        ReindexSegments();
    }

    [RelayCommand]
    private void SplitAtPlayhead()
    {
        if (SourceMedia is null) return;
        long splitTicks = TimeSpan.FromSeconds(PlayheadSeconds).Ticks;
        var target = Segments.FirstOrDefault(s => !s.IsMarker && splitTicks > s.StartTicks + SegmentPlanner.DefaultMinSegmentTicks && splitTicks < s.EndTicks - SegmentPlanner.DefaultMinSegmentTicks);
        if (target is null)
        {
            ErrorMessage = "Hãy di chuyển thanh thời gian vào bên trong một đoạn để chia đôi.";
            return;
        }

        ErrorMessage = string.Empty;
        PushUndoSnapshot();
        long originalEnd = target.EndTicks;
        target.EndTicks = splitTicks;
        int idx = Segments.IndexOf(target);
        Segments.Insert(idx + 1, new SegmentRowVm
        {
            Id = Guid.NewGuid(),
            Label = $"Part {Segments.Count + 1}",
            StartTicks = splitTicks,
            EndTicks = originalEnd,
            IsSelected = true
        });
        ReindexSegments();
    }

    [RelayCommand]
    private void AddMarkerAtPlayhead()
    {
        if (SourceMedia is null) return;
        PushUndoSnapshot();
        long ticks = TimeSpan.FromSeconds(PlayheadSeconds).Ticks;
        Segments.Add(new SegmentRowVm
        {
            Id = Guid.NewGuid(),
            Label = $"Marker {Segments.Count + 1}",
            StartTicks = ticks,
            EndTicks = ticks,
            IsMarker = true,
            IsSelected = false
        });
        ReindexSegments();
    }

    [RelayCommand]
    private void InvertSegments()
    {
        if (SourceMedia is null) return;
        PushUndoSnapshot();
        var domainSegs = Segments.Select(s => s.ToDomain()).ToList();
        var inverted = SegmentPlanner.InvertSegments(domainSegs, true, true, SourceMedia.Duration);
        if (inverted.Count == 0)
        {
            ErrorMessage = "Không thể đảo vùng chọn khi các đoạn đang chồng lấn lên nhau.";
            return;
        }
        ReplaceSegmentsFromDomain(inverted);
    }

    [RelayCommand]
    private void MergeOverlapping()
    {
        PushUndoSnapshot();
        var merged = SegmentPlanner.CombineOverlappingSegments(Segments.Select(s => s.ToDomain()));
        ReplaceSegmentsFromDomain(merged);
    }

    [RelayCommand]
    private void MoveSegmentUp(Guid id)
    {
        int idx = FindSegmentIndex(id);
        if (idx > 0)
        {
            PushUndoSnapshot();
            Segments.Move(idx, idx - 1);
            ReindexSegments();
        }
    }

    [RelayCommand]
    private void MoveSegmentDown(Guid id)
    {
        int idx = FindSegmentIndex(id);
        if (idx >= 0 && idx < Segments.Count - 1)
        {
            PushUndoSnapshot();
            Segments.Move(idx, idx + 1);
            ReindexSegments();
        }
    }

    [RelayCommand]
    private void RemoveSegment(Guid id)
    {
        int idx = FindSegmentIndex(id);
        if (idx >= 0)
        {
            PushUndoSnapshot();
            Segments.RemoveAt(idx);
            ReindexSegments();
        }
    }

    [RelayCommand]
    private void SeekToSegment(Guid id)
    {
        var seg = Segments.FirstOrDefault(s => s.Id == id);
        if (seg is not null)
        {
            PlayheadSeconds = seg.ToDomain().StartSeconds;
            SeekPreviewRequested?.Invoke(TimeSpan.FromTicks(seg.StartTicks));
        }
    }

    [RelayCommand]
    private void Undo()
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push(Segments.Select(s => s.ToDomain()).ToList());
        ReplaceSegmentsFromDomain(_undoStack.Pop());
    }

    [RelayCommand]
    private void Redo()
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push(Segments.Select(s => s.ToDomain()).ToList());
        ReplaceSegmentsFromDomain(_redoStack.Pop());
    }

    [RelayCommand]
    private async Task PreviewPlanAsync()
    {
        if (SourceMedia is null) return;
        ErrorMessage = string.Empty;
        IsBusy = true;

        try
        {
            var settings = await _settingsService.LoadAsync();
            var req = BuildCurrentRequest();
            var (_, _, plans) = await _splitService.BuildPreviewPlanAsync(req, settings);

            Segments.Clear();
            foreach (var p in plans)
            {
                Segments.Add(new SegmentRowVm
                {
                    Id = p.PlannedRange.Id,
                    Index = p.PartNumber,
                    Label = string.IsNullOrWhiteSpace(p.PlannedRange.Label) ? $"Part {p.PartNumber}" : p.PlannedRange.Label,
                    StartTicks = p.PlannedRange.StartTicks,
                    EndTicks = p.PlannedRange.EndTicks,
                    IsSelected = true,
                    EstimatedSizeText = p.EstimatedBytes.HasValue ? $"~{p.EstimatedBytes.Value / 1_000_000.0:F1} MB" : "—",
                    ModeText = p.EffectiveMode.ToString(),
                    WarningText = string.Join("; ", p.Warnings)
                });
            }

            long totalEst = plans.Sum(p => p.EstimatedBytes ?? 0);
            string capInfo = req.MaxBytesPerPart.HasValue ? $" • Giới hạn nghiêm ngặt: < {req.MaxBytesPerPart.Value:N0} bytes" : "";
            PlanSummaryText = $"Dự kiến: {plans.Count} phần • Tổng dung lượng ước tính: ~{totalEst / 1_000_000.0:F1} MB{capInfo}";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DetectIntervalsAsync()
    {
        if (SourceMedia is null || string.IsNullOrWhiteSpace(_environment.FFmpegPath)) return;

        DetectionKind kind = SelectedMethod switch
        {
            SplitMethod.BySilence => DetectionKind.Silence,
            SplitMethod.ByBlackFrames => DetectionKind.BlackFrames,
            _ => DetectionKind.SceneChanges
        };

        if (kind == DetectionKind.Silence && !SourceMedia.HasAudio)
        {
            ErrorMessage = "Video nguồn không có luồng âm thanh nên không thể dò đoạn im lặng.";
            return;
        }

        ErrorMessage = string.Empty;
        IsProcessing = true;
        ProgressPercent = 0;
        ProgressStatusText = $"Đang phân tích ({kind})...";

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            double threshold = kind == DetectionKind.Silence ? -35 : DetectionThreshold;
            var intervals = await _detectionService.DetectAsync(
                SourceMedia.FilePath,
                kind,
                SourceMedia.Duration,
                threshold,
                DetectionMinDuration,
                streamIndex: null,
                _environment.FFmpegPath,
                new Progress<double>(p => ProgressPercent = p),
                _activeCts.Token);

            PushUndoSnapshot();
            var domainList = intervals.Select((d, i) => new SegmentRange
            {
                StartTicks = d.Start.Ticks,
                EndTicks = d.End.Ticks,
                Label = string.IsNullOrWhiteSpace(d.Label) ? $"Detected {i + 1}" : d.Label,
                Selected = true
            }).ToList();

            ReplaceSegmentsFromDomain(domainList);
            SelectedMethod = SplitMethod.Manual;
            ProgressStatusText = $"Phát hiện được {domainList.Count} đoạn ({kind}). Hãy kiểm tra danh sách trước khi xuất.";
        }
        catch (OperationCanceledException)
        {
            ProgressStatusText = "Đã hủy phân tích.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private async Task StartExportAsync()
    {
        if (SourceMedia is null || IsProcessing) return;

        ReleasePreviewRequested?.Invoke();
        ErrorMessage = string.Empty;
        ExportedParts.Clear();
        ManifestPath = null;
        IsProcessing = true;
        ProgressPercent = 0;
        ProgressStatusText = "Đang chuẩn bị cắt/chia...";

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            var settings = await _settingsService.LoadAsync();
            var req = BuildCurrentRequest();
            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                ProgressPercent = p.Percent;
                ProgressStatusText = p.Status;
            });

            var result = await _splitService.ExecuteAsync(req, settings, progress, _activeCts.Token);
            if (result.FinalStatus == JobStatus.Completed)
            {
                foreach (var part in result.Outputs) ExportedParts.Add(part);
                ManifestPath = result.ManifestPath;
                ProgressPercent = 100;
                ProgressStatusText = $"Hoàn tất {result.Outputs.Count} tệp trong {result.ProcessingDuration.TotalSeconds:F1}s!";
            }
            else if (result.FinalStatus == JobStatus.Cancelled)
            {
                ProgressStatusText = "Đã hủy tác vụ.";
            }
            else
            {
                ErrorMessage = result.ErrorMessage ?? "Xuất thất bại.";
                ProgressStatusText = "Thất bại.";
            }
        }
        finally
        {
            IsProcessing = false;
        }
    }

    [RelayCommand]
    private void AddSplitToQueue()
    {
        if (SourceMedia is null) return;
        _queueManager.EnqueueSplit(BuildCurrentRequest());
        ProgressStatusText = $"Đã thêm tác vụ Cắt & Chia '{SourceMedia.FileName}' vào Hàng đợi.";
    }

    [RelayCommand]
    private void Cancel()
    {
        try { _activeCts?.Cancel(); } catch { }
    }

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Chọn thư mục lưu các đoạn đầu ra" };
        if (dialog.ShowDialog() == true) CustomOutputFolder = dialog.FolderName;
    }

    [RelayCommand]
    private void ClearOutputFolder() => CustomOutputFolder = string.Empty;

    [RelayCommand]
    private void OpenOutputFile(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) _shellService.OpenFile(path);
    }

    [RelayCommand]
    private void OpenOutputFolder(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) _shellService.OpenFolderAndSelectFile(path);
    }

    // --- Concat Commands ---
    [RelayCommand]
    private async Task AddConcatFilesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Video Files|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v|All Files|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            foreach (var f in dialog.FileNames)
            {
                if (!ConcatFiles.Contains(f)) ConcatFiles.Add(f);
            }
            await RunConcatPreflightAsync();
        }
    }

    [RelayCommand]
    private void MoveConcatUp(string path)
    {
        int idx = ConcatFiles.IndexOf(path);
        if (idx > 0) ConcatFiles.Move(idx, idx - 1);
    }

    [RelayCommand]
    private void MoveConcatDown(string path)
    {
        int idx = ConcatFiles.IndexOf(path);
        if (idx >= 0 && idx < ConcatFiles.Count - 1) ConcatFiles.Move(idx, idx + 1);
    }

    [RelayCommand]
    private void RemoveConcatFile(string path) => ConcatFiles.Remove(path);

    [RelayCommand]
    private async Task RunConcatPreflightAsync()
    {
        PreflightMessages.Clear();
        if (ConcatFiles.Count < 2)
        {
            ConcatIsCompatible = false;
            ConcatStatusText = "Cần ít nhất 2 video để ghép.";
            return;
        }

        try
        {
            var settings = await _settingsService.LoadAsync();
            var res = await _concatService.PreflightAsync(ConcatFiles.ToList(), settings);
            ConcatIsCompatible = res.IsCompatibleForStreamCopy;
            ConcatStatusText = res.IsCompatibleForStreamCopy
                ? $"Tương thích ghép Stream Copy (tổng thời lượng: {res.TotalExpectedDuration:hh\\:mm\\:ss})."
                : "Các tệp không đồng nhất codec/độ phân giải/audio — cần bật tùy chọn 'Chuẩn hóa khi không tương thích'.";
            foreach (var r in res.IncompatibilityReasons) PreflightMessages.Add(r);
        }
        catch (Exception ex)
        {
            ConcatStatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task StartConcatAsync()
    {
        if (ConcatFiles.Count < 2 || IsProcessing) return;

        ReleasePreviewRequested?.Invoke();
        ErrorMessage = string.Empty;
        ConcatOutputPath = null;
        IsProcessing = true;
        ProgressPercent = 0;

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();

        try
        {
            var settings = await _settingsService.LoadAsync();
            var req = new ConcatRequest
            {
                InputPaths = ConcatFiles.ToList(),
                OutputDirectory = string.IsNullOrWhiteSpace(CustomOutputFolder) ? null : CustomOutputFolder,
                OutputFileName = string.IsNullOrWhiteSpace(ConcatOutputName) ? "merged_output" : ConcatOutputName.Trim(),
                Container = SelectedContainer,
                NormalizeIfIncompatible = ConcatNormalizeIfIncompatible,
                NormalizePreset = SelectedCompressPreset
            };

            var progress = new Progress<(double Percent, string Status)>(p =>
            {
                ProgressPercent = p.Percent;
                ProgressStatusText = p.Status;
            });

            var res = await _concatService.ExecuteAsync(req, settings, progress, _activeCts.Token);
            if (res.FinalStatus == JobStatus.Completed)
            {
                ConcatOutputPath = res.OutputFilePath;
                ConcatStatusText = $"Ghép thành công ({res.OutputSizeBytes / 1_000_000.0:F1} MB) trong {res.ProcessingDuration.TotalSeconds:F1}s!";
            }
            else
            {
                ErrorMessage = res.ErrorMessage ?? "Ghép thất bại.";
            }
        }
        finally
        {
            IsProcessing = false;
        }
    }

    // --- EDL JSON / CSV (P2) ---
    [RelayCommand]
    private void ExportEdlJson()
    {
        var dialog = new SaveFileDialog { Filter = "JSON EDL|*.json", FileName = "segments.edl.json" };
        if (dialog.ShowDialog() == true)
        {
            var data = Segments.Select(s => s.ToDomain()).ToList();
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    [RelayCommand]
    private void ExportEdlCsv()
    {
        var dialog = new SaveFileDialog { Filter = "CSV EDL|*.csv", FileName = "segments.edl.csv" };
        if (dialog.ShowDialog() == true)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Part,StartSeconds,EndSeconds,Label,Selected");
            foreach (var s in Segments)
            {
                var d = s.ToDomain();
                sb.AppendLine($"{s.Index},{d.StartSeconds.ToString("0.###", CultureInfo.InvariantCulture)},{d.EndSeconds.ToString("0.###", CultureInfo.InvariantCulture)},\"{d.Label.Replace("\"", "\"\"")}\",{d.Selected}");
            }
            File.WriteAllText(dialog.FileName, sb.ToString());
        }
    }

    [RelayCommand]
    private void ImportEdlJson()
    {
        var dialog = new OpenFileDialog { Filter = "JSON EDL|*.json" };
        if (dialog.ShowDialog() == true)
        {
            var loaded = JsonSerializer.Deserialize<List<SegmentRange>>(File.ReadAllText(dialog.FileName));
            if (loaded is { Count: > 0 })
            {
                PushUndoSnapshot();
                ReplaceSegmentsFromDomain(loaded);
            }
        }
    }

    private SplitRequest BuildCurrentRequest()
    {
        long? maxBytes = null;
        if (SelectedMethod == SplitMethod.ByFileSize || SelectedProcessingMode == SplitProcessingMode.Smart)
        {
            double mb = SizePresetChip == "Custom"
                ? Math.Max(1.0, CustomMaxMb)
                : (double.TryParse(SizePresetChip, out double p) ? p : 20.0);
            maxBytes = (long)(mb * 1_000_000.0);
        }

        _ = SegmentPlanner.TryParseTimecode(DurationPerPartText, out var segDur);
        if (segDur <= TimeSpan.Zero) segDur = TimeSpan.FromMinutes(1);

        var selectedStreamIds = Streams.Where(s => s.IsSelected).Select(s => s.Index).ToList();

        return new SplitRequest
        {
            SourcePath = SourceMedia!.FilePath,
            Method = SelectedMethod,
            ProcessingMode = SelectedProcessingMode,
            ManualSegments = Segments.Select(s => s.ToDomain()).ToList(),
            RequestedCount = Math.Max(1, RequestedPartCount),
            RequestedDuration = segDur,
            MaxBytesPerPart = maxBytes,
            CompressionPreset = SelectedCompressPreset,
            OutputDirectory = string.IsNullOrWhiteSpace(CustomOutputFolder) ? null : CustomOutputFolder,
            OutputSuffix = string.IsNullOrWhiteSpace(OutputSuffix) ? "_part" : OutputSuffix.Trim(),
            Container = SelectedContainer,
            SelectedStreamIndices = selectedStreamIds,
            InvertSelection = InvertSelection,
            OverflowPolicy = SelectedProcessingMode == SplitProcessingMode.Lossless
                ? OverflowPolicy.FailIfExceeds
                : OverflowPolicy.ResplitOrReencodeSmart
        };
    }

    private void PushUndoSnapshot()
    {
        _undoStack.Push(Segments.Select(s => s.ToDomain()).ToList());
        _redoStack.Clear();
    }

    private void ReplaceSegmentsFromDomain(IReadOnlyList<SegmentRange> items)
    {
        Segments.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            var s = items[i];
            Segments.Add(new SegmentRowVm
            {
                Id = s.Id,
                Index = i + 1,
                Label = string.IsNullOrWhiteSpace(s.Label) ? $"Part {i + 1}" : s.Label,
                StartTicks = s.StartTicks,
                EndTicks = s.EndTicks,
                IsSelected = s.Selected,
                IsMarker = s.IsMarker
            });
        }
    }

    private int FindSegmentIndex(Guid id)
    {
        for (int i = 0; i < Segments.Count; i++)
            if (Segments[i].Id == id) return i;
        return -1;
    }

    private void ReindexSegments()
    {
        for (int i = 0; i < Segments.Count; i++) Segments[i].Index = i + 1;
    }
}
