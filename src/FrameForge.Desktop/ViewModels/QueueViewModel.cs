using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Queue;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;
using Microsoft.Win32;

namespace FrameForge.Desktop.ViewModels;

public sealed partial class QueueItemRowVm : ObservableObject
{
    public Guid Id { get; init; }
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _presetName = string.Empty;
    [ObservableProperty] private JobStatus _status;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string? _outputFilePath;
}

public sealed partial class QueueViewModel : ObservableObject
{
    private readonly QueueManager _queueManager;
    private readonly PresetService _presetService;
    private readonly IShellService _shellService;

    public ObservableCollection<QueueItemRowVm> Items { get; } = [];
    public ObservableCollection<CompressionPreset> AvailablePresets { get; } = [];

    [ObservableProperty] private CompressionPreset? _batchPreset;
    [ObservableProperty] private bool _isRunning;

    public QueueViewModel(QueueManager queueManager, PresetService presetService, IShellService shellService)
    {
        _queueManager = queueManager;
        _presetService = presetService;
        _shellService = shellService;

        _queueManager.QueueChanged += () => System.Windows.Application.Current?.Dispatcher.Invoke(SyncFromManager);
        _queueManager.JobUpdated += job => System.Windows.Application.Current?.Dispatcher.Invoke(() => UpdateSingleRow(job));
        _ = LoadPresetsAsync();
    }

    private async Task LoadPresetsAsync()
    {
        var all = await _presetService.GetAllAsync();
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            AvailablePresets.Clear();
            foreach (var p in all) AvailablePresets.Add(p);
            BatchPreset = AvailablePresets.FirstOrDefault();
        });
    }

    public void SyncFromManager()
    {
        var snapshot = _queueManager.GetSnapshot();
        Items.Clear();
        foreach (var j in snapshot)
        {
            Items.Add(new QueueItemRowVm
            {
                Id = j.Id,
                FileName = j.FileName,
                PresetName = j.DisplayPresetName,
                Status = j.Status,
                StatusMessage = j.StatusMessage,
                ProgressPercent = j.Progress?.Percentage ?? (j.Status == JobStatus.Completed ? 100 : 0),
                OutputFilePath = j.PrimaryOutputPath
            });
        }
        IsRunning = _queueManager.HasActiveJobs;
    }

    private void UpdateSingleRow(QueueJobItem job)
    {
        var row = Items.FirstOrDefault(r => r.Id == job.Id);
        if (row is null)
        {
            SyncFromManager();
            return;
        }
        row.Status = job.Status;
        row.StatusMessage = job.StatusMessage;
        row.PresetName = job.DisplayPresetName;
        row.ProgressPercent = job.Progress?.Percentage ?? (job.Status == JobStatus.Completed ? 100 : 0);
        row.OutputFilePath = job.PrimaryOutputPath;
        IsRunning = _queueManager.HasActiveJobs;
    }

    [RelayCommand]
    private void AddFiles()
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Video Files|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v|All Files|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            var preset = BatchPreset ?? BuiltInPresets.All[0];
            foreach (var file in dialog.FileNames)
            {
                _queueManager.Enqueue(file, preset);
            }
        }
    }

    [RelayCommand]
    private async Task StartQueueAsync()
    {
        IsRunning = true;
        await _queueManager.StartProcessingAsync();
        IsRunning = false;
    }

    [RelayCommand]
    private void CancelAll() => _queueManager.CancelAll();

    [RelayCommand]
    private void ApplyPresetToAllPending()
    {
        if (BatchPreset is not null)
            _queueManager.ApplyPresetToPending(BatchPreset);
    }

    [RelayCommand]
    private void ClearCompleted() => _queueManager.ClearCompleted();

    [RelayCommand]
    private void MoveUp(Guid id) => _queueManager.Move(id, -1);

    [RelayCommand]
    private void MoveDown(Guid id) => _queueManager.Move(id, 1);

    [RelayCommand]
    private void CancelItem(Guid id) => _queueManager.CancelJob(id);

    [RelayCommand]
    private void RetryItem(Guid id) => _queueManager.RetryJob(id);

    [RelayCommand]
    private void RemoveItem(Guid id) => _queueManager.Remove(id);

    [RelayCommand]
    private void OpenItemFile(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) _shellService.OpenFile(path);
    }

    [RelayCommand]
    private void OpenItemFolder(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) _shellService.OpenFolderAndSelectFile(path);
    }
}
