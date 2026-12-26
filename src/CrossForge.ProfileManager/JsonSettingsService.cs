using System.Text.Json;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.ProfileManager;

public sealed class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _settingsFilePath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public AppSettings Current { get; private set; } = new();
    public event EventHandler<AppSettings>? SettingsChanged;

    public JsonSettingsService(string? settingsFilePath = null)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CrossForge");
            Directory.CreateDirectory(dir);
            _settingsFilePath = Path.Combine(dir, "settings.json");
        }
        else
        {
            var dir = Path.GetDirectoryName(settingsFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            _settingsFilePath = settingsFilePath;
        }
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                Current = new AppSettings();
                return Current.Clone();
            }

            var json = await File.ReadAllTextAsync(_settingsFilePath, cancellationToken);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            Current = loaded ?? new AppSettings();
            if (Current.Hotkeys is null || Current.Hotkeys.Count == 0)
            {
                Current.Hotkeys = AppSettings.CreateDefaultHotkeys();
            }
            return Current.Clone();
        }
        catch
        {
            Current = new AppSettings();
            return Current.Clone();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            Current = settings.Clone();
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            var tempPath = _settingsFilePath + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken);
            File.Move(tempPath, _settingsFilePath, overwrite: true);
        }
        finally
        {
            _ioLock.Release();
        }

        SettingsChanged?.Invoke(this, Current.Clone());
    }
}
