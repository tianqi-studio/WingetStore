using System.Text.Json;
using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 基于 System.Text.Json 的设置存储实现。
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly object _sync = new();
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly string _filePath;
    private AppSettings _current = new();

    public SettingsService()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WingetStore");
        _filePath = Path.Combine(directory, "settings.json");
    }

    public AppSettings Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public event EventHandler? Changed;

    public async Task LoadAsync()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var json = await File.ReadAllTextAsync(_filePath).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            if (loaded is null)
            {
                return;
            }

            Normalize(loaded);
            lock (_sync)
            {
                _current = loaded;
            }
        }
        catch
        {
            // 配置损坏时回退到默认值，不阻断启动。
        }
    }

    public async Task SaveAsync()
    {
        await _saveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            AppSettings snapshot;
            lock (_sync)
            {
                snapshot = _current.Clone();
            }

            Normalize(snapshot);
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(snapshot, SerializerOptions);
            await File.WriteAllTextAsync(_filePath, json).ConfigureAwait(false);
        }
        finally
        {
            _saveGate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void Normalize(AppSettings settings)
    {
        if (settings.Theme is not ("System" or "Light" or "Dark"))
        {
            settings.Theme = "System";
        }

        if (settings.DefaultScope is not ("Auto" or "User" or "Machine"))
        {
            settings.DefaultScope = "Auto";
        }

        if (settings.MaxConcurrency is < 1 or > 30)
        {
            settings.MaxConcurrency = 1;
        }

        if (string.IsNullOrWhiteSpace(settings.LastSearchSource))
        {
            settings.LastSearchSource = "全部源";
        }
    }
}
