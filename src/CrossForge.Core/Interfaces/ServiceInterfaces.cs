using CrossForge.Core.Models;

namespace CrossForge.Core.Interfaces;

public interface ICrosshairRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CrosshairProfile>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<CrosshairProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task SaveAsync(CrosshairProfile profile, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
    Task<string> ExportJsonAsync(IEnumerable<string>? profileIds = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CrosshairProfile>> ImportJsonAsync(string jsonContent, CancellationToken cancellationToken = default);
}

public interface IGameProfileRepository
{
    Task<IReadOnlyList<GameProfile>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<GameProfile?> GetByExecutableAsync(string executableName, CancellationToken cancellationToken = default);
    Task SaveAsync(GameProfile gameProfile, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

public interface ISettingsService
{
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

public interface IAppLogger
{
    void Info(string category, string message);
    void Warn(string category, string message);
    void Error(string category, string message, Exception? exception = null);
    IReadOnlyList<string> GetRecentLines(int maxCount = 200);
    string LogDirectory { get; }
}

public interface ILocalizationService
{
    string CurrentLanguage { get; }
    event EventHandler? LanguageChanged;
    void SetLanguage(string languageCode);
    string Get(string key, params object[] args);
}

public interface IStartupService
{
    bool IsStartupEnabled();
    void SetStartupEnabled(bool enabled);
}

public enum VcrdbLookupStatus
{
    CodeExtracted = 0,
    ManualCopyRequired = 1,
    InvalidInput = 2,
    NetworkError = 3
}

public sealed record VcrdbLookupResult(
    VcrdbLookupStatus Status,
    string? ExtractedCode,
    string? SuggestedName,
    string Message,
    string? UrlToOpen);

public interface IVcrdbProvider
{
    Task<VcrdbLookupResult> ResolveInputAsync(string input, CancellationToken cancellationToken = default);
    void OpenHomeInBrowser();
    void OpenBuilderInBrowser(string? shareCode = null);
    void OpenUrlInBrowser(string url);
}

public interface IMonitorService
{
    IReadOnlyList<MonitorInfoModel> GetMonitors();
    MonitorInfoModel? GetPrimaryMonitor();
    MonitorInfoModel? FindMonitorByDeviceName(string? deviceName);
    MonitorInfoModel? FindMonitorContainingPoint(int x, int y);
}

public interface IOverlayController : IDisposable
{
    bool IsVisible { get; }
    nint OverlayWindowHandle { get; }
    string? LastCompatibilityNotice { get; }
    void Initialize();
    void ApplyState(CrosshairModel? model, bool shouldShow, MonitorInfoModel? targetMonitor, OverlayAnchorMode anchorMode, PixelRect? gameWindowRect, int offsetX, int offsetY, bool hideOnRightMouseButton);
    void RefreshMonitors();
    void Hide();
}

public interface IGameDetector : IDisposable
{
    ForegroundWindowInfo? CurrentForeground { get; }
    event EventHandler<ForegroundWindowInfo?>? ForegroundChanged;
    event EventHandler<ForegroundWindowInfo>? TrackedWindowMovedOrResized;
    void Start();
    void Stop();
    void ConfigureTracking(bool trackWindowPosition, uint targetProcessId = 0, bool enableLivenessFallback = true) { }
    IReadOnlyList<RunningProcessEntry> GetRunningWindowedProcesses();
}

public sealed record HotkeyRegistrationResult(HotkeyAction Action, bool Succeeded, string? ErrorMessage);

public interface IGlobalHotkeyService : IDisposable
{
    event EventHandler<HotkeyAction>? HotkeyTriggered;
    void Initialize();
    IReadOnlyList<HotkeyRegistrationResult> ApplyBindings(IReadOnlyDictionary<HotkeyAction, HotkeyBinding> bindings);
    void UnregisterAll();
}

public interface IUpdateService
{
    Version CurrentVersion { get; }
    string RepositoryOwner { get; }
    string RepositoryName { get; }
    string ReleasesPageUrl { get; }
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task<string> DownloadInstallerAsync(UpdateReleaseInfo release, IProgress<UpdateDownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    void LaunchInstallerAndExit(string installerFilePath, Action exitApplication);
    void OpenReleasesPage(string? url = null);
}
