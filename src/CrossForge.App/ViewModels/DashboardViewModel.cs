using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Services;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.App.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly CrossForgeCoordinator _coordinator;
    private readonly IMonitorService _monitors;
    private bool _syncing;
    public bool IsSuspended { get; private set; }

    [ObservableProperty] private CrosshairModel? _previewModel;
    [ObservableProperty] private PreviewBackgroundPreset _backgroundPreset = PreviewBackgroundPreset.Dark;
    [ObservableProperty] private string _activeProfileName = "-";
    [ObservableProperty] private string _activeProfileSource = "-";
    [ObservableProperty] private string _activeModeLabel = "Global Overlay Mode";
    [ObservableProperty] private string _overlayEnabledLabel = "เปิดใช้งานอยู่";
    [ObservableProperty] private string _crosshairVisibleLabel = "กำลังแสดงผล";
    [ObservableProperty] private string _gameDetectedLabel = "ไม่พบเกมที่กำหนด (Global)";
    [ObservableProperty] private string _detectedProcessLabel = "-";
    [ObservableProperty] private string _detectedWindowTitle = "-";
    [ObservableProperty] private string _activeMonitorLabel = "-";
    [ObservableProperty] private bool _isOverlayEnabled;
    [ObservableProperty] private bool _isCrosshairVisible;
    [ObservableProperty] private bool _isGameMatched;
    [ObservableProperty] private double _quickScale = 1.0;
    [ObservableProperty] private double _quickOpacity = 1.0;
    [ObservableProperty] private string? _compatibilityNotice;
    [ObservableProperty] private string _hotkeySummary = "F8 เปิด/ปิด Overlay · F9 ซ่อน/แสดงเป้า · F10/F11 เปลี่ยนเป้า";

    public ILocalizationService Loc => _coordinator.Loc;
    public ObservableCollection<CrosshairProfile> FavoriteProfiles { get; } = [];
    public PreviewBackgroundPreset[] BackgroundOptions { get; } = Enum.GetValues<PreviewBackgroundPreset>();

    public event EventHandler<AppPage>? QuickNavigateRequested;

    public DashboardViewModel(CrossForgeCoordinator coordinator, IMonitorService monitors)
    {
        _coordinator = coordinator;
        _monitors = monitors;
        _coordinator.StateChanged += (_, _) => Refresh();
        _coordinator.ProfilesChanged += (_, _) => RefreshFavorites();
        _coordinator.Loc.LanguageChanged += (_, _) => Refresh();
    }

    public void Suspend()
    {
        IsSuspended = true;
        PreviewModel = null;
        FavoriteProfiles.Clear();
    }

    public void Resume() => IsSuspended = false;

    public void Refresh()
    {
        if (IsSuspended) return;
        _syncing = true;
        try
        {
            var settings = _coordinator.Settings;
            var active = _coordinator.ActiveProfile;
            var decision = _coordinator.CurrentDecision;
            var fg = _coordinator.CurrentForeground;

            BackgroundPreset = settings.PreviewBackground;
            IsOverlayEnabled = settings.OverlayEnabled;
            IsCrosshairVisible = settings.CrosshairVisible;

            var loc = _coordinator.Loc;
            OverlayEnabledLabel = settings.OverlayEnabled ? loc.Get("Dash_OverlayEnabled") : loc.Get("Dash_OverlayDisabled");
            CrosshairVisibleLabel = settings.CrosshairVisible ? loc.Get("Dash_CrosshairVisible") : loc.Get("Dash_CrosshairHidden");

            ActiveModeLabel = settings.OverlayMode switch
            {
                OverlayMode.Global => loc.Get("Dash_ModeGlobal"),
                OverlayMode.PerGame => loc.Get("Dash_ModePerGame"),
                _ => loc.Get("Dash_ModeManual")
            };

            if (active is not null)
            {
                PreviewModel = active.Settings.Clone();
                ActiveProfileName = active.Name;
                ActiveProfileSource = active.Source.ToString();
                QuickScale = Math.Clamp(active.Settings.Scale, 0.25, 3.5);
                QuickOpacity = Math.Clamp(active.Settings.MasterOpacity, 0.05, 1.0);
            }
            else
            {
                PreviewModel = null;
                ActiveProfileName = loc.Get("Dash_NoProfile");
                ActiveProfileSource = "-";
            }

            if (decision?.MatchedGame is not null)
            {
                IsGameMatched = true;
                GameDetectedLabel = decision.MatchedGame.GameName;
                DetectedProcessLabel = $"{decision.MatchedGame.ExecutableName} (Matched)";
            }
            else if (fg is not null)
            {
                IsGameMatched = false;
                GameDetectedLabel = $"{fg.ProcessName}.exe";
                DetectedProcessLabel = $"{fg.ProcessName}.exe (Global)";
            }
            else
            {
                IsGameMatched = false;
                GameDetectedLabel = loc.Get("Dash_IdleDesktop");
                DetectedProcessLabel = loc.Get("Dash_NoFocusWindow");
            }

            DetectedWindowTitle = string.IsNullOrWhiteSpace(fg?.WindowTitle) ? "-" : fg.WindowTitle;

            var targetMon = decision?.TargetMonitor ?? _monitors.FindMonitorByDeviceName(settings.SelectedMonitorDeviceName);
            ActiveMonitorLabel = targetMon is not null ? targetMon.FriendlyName : "-";

            CompatibilityNotice = settings.ShowCompatibilityBanner ? decision?.CompatibilityNotice : null;

            var hk = settings.Hotkeys;
            HotkeySummary =
                $"{hk.GetValueOrDefault(HotkeyAction.ToggleOverlay)?.ToDisplayString() ?? "F8"} Overlay  ·  " +
                $"{hk.GetValueOrDefault(HotkeyAction.ToggleCrosshairVisibility)?.ToDisplayString() ?? "F9"} {loc.Get("Common_Apply")}  ·  " +
                $"{hk.GetValueOrDefault(HotkeyAction.NextCrosshair)?.ToDisplayString() ?? "F10"} / " +
                $"{hk.GetValueOrDefault(HotkeyAction.PreviousCrosshair)?.ToDisplayString() ?? "F11"}";

            RefreshFavorites();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshFavorites()
    {
        if (IsSuspended) return;
        FavoriteProfiles.Clear();
        var favs = _coordinator.Crosshairs.Where(p => p.IsFavorite).Take(8).ToList();
        if (favs.Count == 0)
        {
            favs = _coordinator.Crosshairs.Take(6).ToList();
        }
        foreach (var item in favs) FavoriteProfiles.Add(item);
    }

    async partial void OnQuickScaleChanged(double value)
    {
        if (_syncing || _coordinator.ActiveProfile is null) return;
        float delta = (float)value - _coordinator.ActiveProfile.Settings.Scale;
        if (MathF.Abs(delta) >= 0.01f)
        {
            await _coordinator.AdjustActiveScaleAsync(delta);
        }
    }

    async partial void OnQuickOpacityChanged(double value)
    {
        if (_syncing || _coordinator.ActiveProfile is null) return;
        float delta = (float)value - _coordinator.ActiveProfile.Settings.MasterOpacity;
        if (MathF.Abs(delta) >= 0.01f)
        {
            await _coordinator.AdjustActiveOpacityAsync(delta);
        }
    }

    async partial void OnBackgroundPresetChanged(PreviewBackgroundPreset value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.PreviewBackground = value);
    }

    [RelayCommand]
    private async Task ToggleOverlayAsync() => await _coordinator.ToggleOverlayAsync();

    [RelayCommand]
    private async Task ToggleVisibilityAsync() => await _coordinator.ToggleVisibilityAsync();

    [RelayCommand]
    private async Task NextCrosshairAsync() => await _coordinator.CycleCrosshairAsync(+1);

    [RelayCommand]
    private async Task PreviousCrosshairAsync() => await _coordinator.CycleCrosshairAsync(-1);

    [RelayCommand]
    private async Task ApplyFavoriteAsync(CrosshairProfile? profile)
    {
        if (profile is not null)
        {
            await _coordinator.ApplyCrosshairAsync(profile);
            _coordinator.PublishToast($"ใช้งาน '{profile.Name}' เรียบร้อย", ToastSeverity.Success);
        }
    }

    [RelayCommand]
    private void EditActiveInDesigner()
    {
        if (_coordinator.ActiveProfile is not null)
        {
            _coordinator.RequestEditInDesigner(_coordinator.ActiveProfile);
        }
    }

    [RelayCommand]
    private void GoToLibrary() => QuickNavigateRequested?.Invoke(this, AppPage.Library);

    [RelayCommand]
    private void GoToDesigner() => QuickNavigateRequested?.Invoke(this, AppPage.Designer);

    [RelayCommand]
    private void GoToImportCode() => QuickNavigateRequested?.Invoke(this, AppPage.ImportCode);

    [RelayCommand]
    private void OpenWebCrosshairFinder()
    {
        Process.Start(new ProcessStartInfo("https://www.vcrdb.net/") { UseShellExecute = true });
    }
}
