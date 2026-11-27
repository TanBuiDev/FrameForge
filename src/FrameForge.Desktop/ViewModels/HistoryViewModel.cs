using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrameForge.Application.Abstractions;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;

namespace FrameForge.Desktop.ViewModels;

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly HistoryService _historyService;
    private readonly IShellService _shellService;

    public ObservableCollection<HistoryEntry> Entries { get; } = [];
    [ObservableProperty] private string _searchQuery = string.Empty;

    private IReadOnlyList<HistoryEntry> _allEntries = [];

    public HistoryViewModel(HistoryService historyService, IShellService shellService)
    {
        _historyService = historyService;
        _shellService = shellService;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        _allEntries = await _historyService.GetAllAsync();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Entries.Clear();
        var filtered = string.IsNullOrWhiteSpace(SearchQuery)
            ? _allEntries
            : _allEntries.Where(e =>
                e.InputFileName.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)
                || e.PresetName.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase));

        foreach (var item in filtered) Entries.Add(item);
    }

    [RelayCommand]
    private void OpenOutput(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) _shellService.OpenFile(path);
    }

    [RelayCommand]
    private void OpenFolder(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) _shellService.OpenFolderAndSelectFile(path);
    }

    [RelayCommand]
    private async Task DeleteEntryAsync(Guid id)
    {
        await _historyService.RemoveAsync(id);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ClearAllAsync()
    {
        await _historyService.ClearAsync();
        await RefreshAsync();
    }
}
