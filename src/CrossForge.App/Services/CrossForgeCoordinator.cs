using System.Diagnostics;
using System.Windows;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.GameDetection;

namespace CrossForge.App.Services;

public enum ToastSeverity
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

public sealed record ToastNotification(string Message, ToastSeverity Severity);

/// <summary>
/// Central runtime orchestrator wiring OverlayController, WinEventGameDetector, Hotkeys, and Repositories on the UI thread.
/// </summary>
public sealed class CrossForgeCoordinator : IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly ICrosshairRepository _crosshairRepo;
    private readonly IGameProfileRepository _gameRepo;
    private readonly IOverlayController _overlay;
    private readonly IGameDetector _detector;
    private readonly IGlobalHotkeyService _hotkeys;
    private readonly IMonitorService _monitors;
    private readonly ILocalizationService _localization;
    private readonly IStartupService _startup;
    private readonly IAppLogger _logger;
    private readonly GameProfileMatcher _matcher = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private List<CrosshairProfile> _crosshairs = [];
    private List<GameProfile> _gameProfiles = [];
    private ForegroundWindowInfo? _currentForeground;
    private bool _initialized;
    private bool _disposed;

    public AppSettings Settings { get; private set; } = new();
    public ILocalizationService Loc => _localization;
    public IReadOnlyList<CrosshairProfile> Crosshairs => _crosshairs;
    public IReadOnlyList<GameProfile> GameProfiles => _gameProfiles;
    public CrosshairProfile? ActiveProfile { get; private set; }
    public OverlayResolutionDecision? CurrentDecision { get; private set; }
    public ForegroundWindowInfo? CurrentForeground => _currentForeground;
    public IReadOnlyList<HotkeyRegistrationResult> LastHotkeyResults { get; private set; } = [];

    public event EventHandler? StateChanged;
    public event EventHandler? ProfilesChanged;
    public event EventHandler? GameProfilesChanged;
    public event EventHandler<CrosshairProfile>? OpenInDesignerRequested;
    public event EventHandler<ToastNotification>? ToastRequested;
    public event EventHandler<UpdateReleaseInfo>? UpdatePromptRequested;

    public void RequestUpdatePrompt(UpdateReleaseInfo release) =>
        UpdatePromptRequested?.Invoke(this, release);

    public void PublishToast(string message, ToastSeverity severity = ToastSeverity.Info)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            ToastRequested?.Invoke(this, new ToastNotification(message, severity));
        }
    }

    public void NotifyHiddenToTray() =>
        PublishToast(_localization.Get("Toast_HiddenToTray"), ToastSeverity.Info);

    public CrossForgeCoordinator(
        ISettingsService settingsService,
        ICrosshairRepository crosshairRepo,
        IGameProfileRepository gameRepo,
        IOverlayController overlay,
        IGameDetector detector,
        IGlobalHotkeyService hotkeys,
        IMonitorService monitors,
        ILocalizationService localization,
        IStartupService startup,
        IAppLogger logger)
    {
        _settingsService = settingsService;
        _crosshairRepo = crosshairRepo;
        _gameRepo = gameRepo;
        _overlay = overlay;
        _detector = detector;
        _hotkeys = hotkeys;
        _monitors = monitors;
        _localization = localization;
        _startup = startup;
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;

        Settings = await _settingsService.LoadAsync();
        _localization.SetLanguage(Settings.Language);

        await ReloadCrosshairsAsync();
        await ReloadGameProfilesAsync();

        if (string.IsNullOrWhiteSpace(Settings.ActiveProfileId) ||
            !_crosshairs.Any(c => c.Id == Settings.ActiveProfileId))
        {
            var first = _crosshairs.FirstOrDefault();
            Settings.ActiveProfileId = first?.Id;
            Settings.GlobalProfileId ??= first?.Id;
            await _settingsService.SaveAsync(Settings);
        }

        _overlay.Initialize();
        _hotkeys.Initialize();
        _hotkeys.HotkeyTriggered += OnHotkeyTriggered;
        ApplyHotkeysInternal();

        _detector.ForegroundChanged += OnForegroundChanged;
        _detector.TrackedWindowMovedOrResized += OnTrackedWindowMovedOrResized;
        _detector.Start();

        ReevaluateOverlay();
        _logger.Info("Coordinator", $"CrossForge initialized with {_crosshairs.Count} crosshairs and {_gameProfiles.Count} game profiles.");
    }

    public async Task ReloadCrosshairsAsync()
    {
        _crosshairs = (await _crosshairRepo.GetAllAsync()).ToList();
        ProfilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ReloadGameProfilesAsync()
    {
        _gameProfiles = (await _gameRepo.GetAllAsync()).ToList();
        GameProfilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveAndApplyCrosshairAsync(CrosshairProfile profile, bool setAsActive = true)
    {
        await _crosshairRepo.SaveAsync(profile);
        await ReloadCrosshairsAsync();

        if (setAsActive)
        {
            Settings.ActiveProfileId = profile.Id;
            Settings.GlobalProfileId ??= profile.Id;
            await _settingsService.SaveAsync(Settings);
        }

        ReevaluateOverlay();
    }

    public async Task ApplyCrosshairAsync(CrosshairProfile profile)
    {
        Settings.ActiveProfileId = profile.Id;
        Settings.GlobalProfileId = profile.Id;
        await _settingsService.SaveAsync(Settings);
        ReevaluateOverlay();
    }

    public async Task DeleteCrosshairAsync(string id)
    {
        await _crosshairRepo.DeleteAsync(id);
        await ReloadCrosshairsAsync();

        if (string.Equals(Settings.ActiveProfileId, id, StringComparison.OrdinalIgnoreCase))
        {
            Settings.ActiveProfileId = _crosshairs.FirstOrDefault()?.Id;
            Settings.GlobalProfileId = Settings.ActiveProfileId;
            await _settingsService.SaveAsync(Settings);
        }

        ReevaluateOverlay();
    }

    public async Task SaveGameProfileAsync(GameProfile profile)
    {
        await _gameRepo.SaveAsync(profile);
        await ReloadGameProfilesAsync();
        ReevaluateOverlay();
    }

    public async Task DeleteGameProfileAsync(string id)
    {
        await _gameRepo.DeleteAsync(id);
        await ReloadGameProfilesAsync();
        ReevaluateOverlay();
    }

    public async Task UpdateSettingsAsync(Action<AppSettings> mutate, bool rebindHotkeys = false)
    {
        mutate(Settings);
        _localization.SetLanguage(Settings.Language);
        await _settingsService.SaveAsync(Settings);
        if (rebindHotkeys)
        {
            ApplyHotkeysInternal();
        }
        ReevaluateOverlay();
    }

    public void RequestEditInDesigner(CrosshairProfile profile) =>
        OpenInDesignerRequested?.Invoke(this, profile);

    public async Task ToggleOverlayAsync()
    {
        Settings.OverlayEnabled = !Settings.OverlayEnabled;
        ReevaluateOverlay();
        PublishToast(
            Settings.OverlayEnabled ? _localization.Get("Toast_OverlayEnabled") : _localization.Get("Toast_OverlayDisabled"),
            Settings.OverlayEnabled ? ToastSeverity.Success : ToastSeverity.Info);
        await _settingsService.SaveAsync(Settings);
    }

    public async Task ToggleVisibilityAsync()
    {
        Settings.CrosshairVisible = !Settings.CrosshairVisible;
        ReevaluateOverlay();
        PublishToast(
            Settings.CrosshairVisible ? _localization.Get("Toast_CrosshairShown") : _localization.Get("Toast_CrosshairHidden"),
            ToastSeverity.Info);
        await _settingsService.SaveAsync(Settings);
    }

    public async Task CycleCrosshairAsync(int step)
    {
        if (_crosshairs.Count == 0) return;

        int currentIdx = _crosshairs.FindIndex(c => string.Equals(c.Id, Settings.ActiveProfileId, StringComparison.OrdinalIgnoreCase));
        if (currentIdx < 0) currentIdx = 0;

        int nextIdx = (currentIdx + step % _crosshairs.Count + _crosshairs.Count) % _crosshairs.Count;
        await ApplyCrosshairAsync(_crosshairs[nextIdx]);
    }

    public async Task AdjustActiveScaleAsync(float delta)
    {
        if (ActiveProfile is null) return;
        var next = Math.Clamp(MathF.Round(ActiveProfile.Settings.Scale + delta, 2), 0.25f, 3.5f);
        ActiveProfile.Settings.Scale = next;
        await _crosshairRepo.SaveAsync(ActiveProfile);
        await ReloadCrosshairsAsync();
        ReevaluateOverlay();
    }

    public async Task AdjustActiveOpacityAsync(float delta)
    {
        if (ActiveProfile is null) return;
        var next = Math.Clamp(MathF.Round(ActiveProfile.Settings.MasterOpacity + delta, 2), 0.05f, 1.0f);
        ActiveProfile.Settings.MasterOpacity = next;
        await _crosshairRepo.SaveAsync(ActiveProfile);
        await ReloadCrosshairsAsync();
        ReevaluateOverlay();
    }

    public async Task TogglePositionLockAsync()
    {
        Settings.LockPosition = !Settings.LockPosition;
        await _settingsService.SaveAsync(Settings);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ResetGlobalPositionAsync()
    {
        if (Settings.LockPosition) return;
        Settings.GlobalOffsetX = 0;
        Settings.GlobalOffsetY = 0;
        await _settingsService.SaveAsync(Settings);
        ReevaluateOverlay();
    }

    public IReadOnlyList<HotkeyRegistrationResult> ApplyHotkeysInternal()
    {
        LastHotkeyResults = _hotkeys.ApplyBindings(Settings.Hotkeys);
        foreach (var item in LastHotkeyResults.Where(r => !r.Succeeded))
        {
            _logger.Warn("Hotkeys", item.ErrorMessage ?? $"Failed to register hotkey for {item.Action}");
        }
        return LastHotkeyResults;
    }

    public void ReevaluateOverlay()
    {
        if (_disposed) return;

        var decision = _matcher.Resolve(
            Settings,
            _crosshairs,
            _gameProfiles,
            _currentForeground,
            _monitors,
            _ownPid);

        CurrentDecision = decision;
        ActiveProfile = decision.SelectedProfile;

        _overlay.ApplyState(
            decision.SelectedProfile?.Settings,
            decision.ShouldShow,
            decision.TargetMonitor,
            decision.AnchorMode,
            decision.GameWindowRect,
            decision.OffsetX,
            decision.OffsetY,
            Settings.HideOnRightMouseButton);

        bool trackPos = decision.ShouldShow &&
                        decision.AnchorMode == OverlayAnchorMode.GameWindowCenter &&
                        _currentForeground is not null;
        uint targetPid = trackPos ? _currentForeground!.ProcessId : 0;
        bool enableLiveness = !(Settings.OverlayMode == OverlayMode.Manual &&
                                Settings.VisibilityRule == OverlayVisibilityRule.AlwaysShow);
        _detector.ConfigureTracking(trackPos, targetPid, enableLiveness);

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnForegroundChanged(object? sender, ForegroundWindowInfo? info)
    {
        RunOnUiThread(() =>
        {
            _currentForeground = info;
            ReevaluateOverlay();
        });
    }

    private void OnTrackedWindowMovedOrResized(object? sender, ForegroundWindowInfo info)
    {
        RunOnUiThread(() =>
        {
            _currentForeground = info;
            ReevaluateOverlay();
        });
    }

    private void OnHotkeyTriggered(object? sender, HotkeyAction action)
    {
        RunOnUiThread(async () =>
        {
            switch (action)
            {
                case HotkeyAction.ToggleOverlay:
                    await ToggleOverlayAsync();
                    break;
                case HotkeyAction.ToggleCrosshairVisibility:
                    await ToggleVisibilityAsync();
                    break;
                case HotkeyAction.NextCrosshair:
                    await CycleCrosshairAsync(+1);
                    break;
                case HotkeyAction.PreviousCrosshair:
                    await CycleCrosshairAsync(-1);
                    break;
                case HotkeyAction.IncreaseScale:
                    await AdjustActiveScaleAsync(+0.1f);
                    break;
                case HotkeyAction.DecreaseScale:
                    await AdjustActiveScaleAsync(-0.1f);
                    break;
                case HotkeyAction.IncreaseOpacity:
                    await AdjustActiveOpacityAsync(+0.1f);
                    break;
                case HotkeyAction.DecreaseOpacity:
                    await AdjustActiveOpacityAsync(-0.1f);
                    break;
                case HotkeyAction.TogglePositionLock:
                    await TogglePositionLockAsync();
                    break;
                case HotkeyAction.ResetPosition:
                    await ResetGlobalPositionAsync();
                    break;
            }
        });
    }

    private void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null &&
            !dispatcher.HasShutdownStarted &&
            !dispatcher.HasShutdownFinished &&
            dispatcher.Thread.IsAlive)
        {
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                dispatcher.BeginInvoke(action);
            }
            return;
        }

        action();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _detector.ForegroundChanged -= OnForegroundChanged;
        _detector.TrackedWindowMovedOrResized -= OnTrackedWindowMovedOrResized;
        _hotkeys.HotkeyTriggered -= OnHotkeyTriggered;
        _detector.Dispose();
        _hotkeys.Dispose();
        _overlay.Dispose();
    }
}
