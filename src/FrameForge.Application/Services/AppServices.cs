using FrameForge.Application.Abstractions;
using FrameForge.Domain.Entities;

namespace FrameForge.Application.Services;

public sealed class PresetService
{
    private const string FileName = "presets.json";
    private readonly IJsonFileStore _store;
    private List<CompressionPreset> _customPresets = [];
    private bool _loaded;

    public PresetService(IJsonFileStore store)
    {
        _store = store;
    }

    public async Task<IReadOnlyList<CompressionPreset>> GetAllAsync(CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return [.. BuiltInPresets.All, .. _customPresets];
    }

    public async Task<CompressionPreset> SaveCustomPresetAsync(CompressionPreset preset, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        var sanitized = preset with
        {
            Id = string.IsNullOrWhiteSpace(preset.Id) || BuiltInPresets.All.Any(b => b.Id == preset.Id)
                ? $"custom-{Guid.NewGuid():N}"
                : preset.Id,
            IsBuiltIn = false
        };

        int existingIdx = _customPresets.FindIndex(p => p.Id == sanitized.Id);
        if (existingIdx >= 0)
            _customPresets[existingIdx] = sanitized;
        else
            _customPresets.Add(sanitized);

        await _store.SaveAsync(FileName, _customPresets, ct);
        return sanitized;
    }

    public async Task<bool> DeleteCustomPresetAsync(string id, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        int removed = _customPresets.RemoveAll(p => p.Id == id && !p.IsBuiltIn);
        if (removed > 0)
        {
            await _store.SaveAsync(FileName, _customPresets, ct);
            return true;
        }
        return false;
    }

    private async Task EnsureLoadedAsync(CancellationToken ct)
    {
        if (_loaded) return;
        _customPresets = await _store.LoadAsync(FileName, () => new List<CompressionPreset>(), ct);
        _loaded = true;
    }
}

public sealed class SettingsService
{
    private const string FileName = "settings.json";
    private readonly IJsonFileStore _store;
    private AppSettings? _cached;

    public SettingsService(IJsonFileStore store)
    {
        _store = store;
    }

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        _cached ??= await _store.LoadAsync(FileName, () => new AppSettings(), ct);
        return _cached;
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        _cached = settings;
        await _store.SaveAsync(FileName, settings, ct);
    }
}

public sealed class HistoryService
{
    private const string FileName = "history.json";
    private readonly IJsonFileStore _store;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<HistoryEntry>? _entries;

    public HistoryService(IJsonFileStore store)
    {
        _store = store;
    }

    public async Task<IReadOnlyList<HistoryEntry>> GetAllAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _entries ??= await _store.LoadAsync(FileName, () => new List<HistoryEntry>(), ct);
            return _entries.OrderByDescending(e => e.CompletedAtUtc).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddAsync(HistoryEntry entry, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _entries ??= await _store.LoadAsync(FileName, () => new List<HistoryEntry>(), ct);
            _entries.Insert(0, entry);
            if (_entries.Count > 500)
            {
                _entries = _entries.Take(500).ToList();
            }
            await _store.SaveAsync(FileName, _entries, ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task RemoveAsync(Guid id, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _entries ??= await _store.LoadAsync(FileName, () => new List<HistoryEntry>(), ct);
            if (_entries.RemoveAll(e => e.Id == id) > 0)
            {
                await _store.SaveAsync(FileName, _entries, ct);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            _entries = [];
            await _store.SaveAsync(FileName, _entries, ct);
        }
        finally
        {
            _lock.Release();
        }
    }
}
