using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CrossForge.App.Helpers;
using CrossForge.App.Services;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.App.ViewModels;

public sealed partial class HotkeyItemViewModel : ObservableObject
{
    public HotkeyAction Action { get; }
    public string ActionLabel { get; }
    [ObservableProperty] private HotkeyBinding _binding;
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private string _bindingDisplay;
    [ObservableProperty] private string? _registrationWarning;

    public HotkeyItemViewModel(HotkeyAction action, string actionLabel, HotkeyBinding binding, string? warning)
    {
        Action = action;
        ActionLabel = actionLabel;
        _binding = binding.Clone();
        _bindingDisplay = _binding.ToDisplayString();
        _registrationWarning = warning;
    }

    public void UpdateBinding(HotkeyBinding binding, string? warning)
    {
        Binding = binding.Clone();
        BindingDisplay = Binding.ToDisplayString();
        RegistrationWarning = warning;
        IsRecording = false;
    }
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly CrossForgeCoordinator _coordinator;
    private readonly IMonitorService _monitors;
    private readonly IStartupService _startup;
    private readonly ILocalizationService _loc;
    private readonly IAppLogger _logger;
    private readonly IUpdateService _updateService;
    private bool _syncing;

    // General & Appearance
    [ObservableProperty] private bool _showCompatibilityBanner = true;
    [ObservableProperty] private PreviewBackgroundPreset _previewBackground = PreviewBackgroundPreset.Dark;

    // Updates
    [ObservableProperty] private bool _autoCheckUpdatesOnStartup = true;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private string? _updateStatusText;
    public string CurrentVersionDisplay { get; }

    // Overlay
    [ObservableProperty] private OverlayVisibilityRule _visibilityRule = OverlayVisibilityRule.AlwaysShow;
    [ObservableProperty] private bool _hideOnRightMouseButton;

    // System Tray
    [ObservableProperty] private bool _closeToTray = true;
    [ObservableProperty] private bool _startMinimizedToTray;

    // Display & Position
    [ObservableProperty] private bool _lockPosition;
    [ObservableProperty] private int _globalOffsetX;
    [ObservableProperty] private int _globalOffsetY;
    [ObservableProperty] private MonitorInfoModel? _selectedMonitor;

    // Startup, Theme & Language
    [ObservableProperty] private string _selectedLanguage = "th-TH";
    [ObservableProperty] private AppThemeOption? _selectedTheme;
    [ObservableProperty] private bool _launchAtStartup;

    // Hotkeys
    [ObservableProperty] private HotkeyItemViewModel? _recordingTarget;
    [ObservableProperty] private string? _statusMessage;

    public ILocalizationService Loc => _loc;
    public IReadOnlyList<AppThemeOption> Themes => ThemeManager.AvailableThemes;
    public ObservableCollection<MonitorInfoModel> Monitors { get; } = [];
    public ObservableCollection<HotkeyItemViewModel> HotkeyItems { get; } = [];
    public OverlayVisibilityRule[] VisibilityRules { get; } = Enum.GetValues<OverlayVisibilityRule>();
    public PreviewBackgroundPreset[] BackgroundOptions { get; } = Enum.GetValues<PreviewBackgroundPreset>();
    public string[] Languages { get; } = ["th-TH", "en-US"];

    public SettingsViewModel(
        CrossForgeCoordinator coordinator,
        IMonitorService monitors,
        IStartupService startup,
        ILocalizationService loc,
        IAppLogger logger,
        IUpdateService updateService)
    {
        _coordinator = coordinator;
        _monitors = monitors;
        _startup = startup;
        _loc = loc;
        _logger = logger;
        _updateService = updateService;
        CurrentVersionDisplay = $"v{updateService.CurrentVersion.ToString(3)} · GitHub: {updateService.RepositoryOwner}/{updateService.RepositoryName}";
        _loc.LanguageChanged += (_, _) => RefreshHotkeys();
    }

    public void Refresh()
    {
        _syncing = true;
        try
        {
            var s = _coordinator.Settings;
            ShowCompatibilityBanner = s.ShowCompatibilityBanner;
            PreviewBackground = s.PreviewBackground;
            AutoCheckUpdatesOnStartup = s.AutoCheckUpdatesOnStartup;
            VisibilityRule = s.VisibilityRule;
            HideOnRightMouseButton = s.HideOnRightMouseButton;
            CloseToTray = s.CloseToTray;
            StartMinimizedToTray = s.StartMinimizedToTray;
            LockPosition = s.LockPosition;
            GlobalOffsetX = s.GlobalOffsetX;
            GlobalOffsetY = s.GlobalOffsetY;
            SelectedLanguage = s.Language;
            var normalizedTheme = ThemeManager.NormalizeThemeId(s.AppTheme);
            SelectedTheme = Themes.FirstOrDefault(t => string.Equals(t.Id, normalizedTheme, StringComparison.OrdinalIgnoreCase)) ?? Themes[0];
            LaunchAtStartup = _startup.IsStartupEnabled() || s.LaunchAtStartup;

            RefreshMonitors();
            RefreshHotkeys();
        }
        finally
        {
            _syncing = false;
        }
    }

    [RelayCommand]
    private void RefreshMonitors()
    {
        Monitors.Clear();
        foreach (var m in _monitors.GetMonitors()) Monitors.Add(m);
        SelectedMonitor = Monitors.FirstOrDefault(m =>
            string.Equals(m.DeviceName, _coordinator.Settings.SelectedMonitorDeviceName, StringComparison.OrdinalIgnoreCase))
            ?? Monitors.FirstOrDefault(m => m.IsPrimary)
            ?? Monitors.FirstOrDefault();
    }

    private void RefreshHotkeys()
    {
        var results = _coordinator.LastHotkeyResults.ToDictionary(r => r.Action);
        HotkeyItems.Clear();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            var binding = _coordinator.Settings.Hotkeys.TryGetValue(action, out var b)
                ? b
                : new HotkeyBinding { VirtualKey = 0, Enabled = false };
            var warning = results.TryGetValue(action, out var res) && !res.Succeeded ? res.ErrorMessage : null;
            HotkeyItems.Add(new HotkeyItemViewModel(action, FormatActionLabel(action), binding, warning));
        }
    }

    async partial void OnShowCompatibilityBannerChanged(bool value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.ShowCompatibilityBanner = value);
    }

    async partial void OnPreviewBackgroundChanged(PreviewBackgroundPreset value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.PreviewBackground = value);
    }

    async partial void OnVisibilityRuleChanged(OverlayVisibilityRule value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.VisibilityRule = value);
    }

    async partial void OnHideOnRightMouseButtonChanged(bool value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.HideOnRightMouseButton = value);
    }

    async partial void OnCloseToTrayChanged(bool value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.CloseToTray = value);
        _coordinator.PublishToast(_loc.Get("Toast_Saved"), ToastSeverity.Success);
    }

    async partial void OnStartMinimizedToTrayChanged(bool value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.StartMinimizedToTray = value);
    }

    async partial void OnLockPositionChanged(bool value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.LockPosition = value);
    }

    async partial void OnGlobalOffsetXChanged(int value)
    {
        if (_syncing || LockPosition) return;
        await _coordinator.UpdateSettingsAsync(s => s.GlobalOffsetX = value);
    }

    async partial void OnGlobalOffsetYChanged(int value)
    {
        if (_syncing || LockPosition) return;
        await _coordinator.UpdateSettingsAsync(s => s.GlobalOffsetY = value);
    }

    async partial void OnSelectedMonitorChanged(MonitorInfoModel? value)
    {
        if (_syncing || value is null) return;
        await _coordinator.UpdateSettingsAsync(s => s.SelectedMonitorDeviceName = value.DeviceName);
    }

    async partial void OnSelectedLanguageChanged(string value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.Language = value);
    }

    async partial void OnSelectedThemeChanged(AppThemeOption? value)
    {
        if (_syncing || value is null) return;
        ThemeManager.ApplyTheme(value.Id);
        await _coordinator.UpdateSettingsAsync(s => s.AppTheme = value.Id);
    }

    [RelayCommand]
    private void SelectTheme(AppThemeOption? option)
    {
        if (option is not null)
        {
            SelectedTheme = option;
        }
    }

    async partial void OnLaunchAtStartupChanged(bool value)
    {
        if (_syncing) return;
        _startup.SetStartupEnabled(value);
        await _coordinator.UpdateSettingsAsync(s => s.LaunchAtStartup = value);
    }

    async partial void OnAutoCheckUpdatesOnStartupChanged(bool value)
    {
        if (_syncing) return;
        await _coordinator.UpdateSettingsAsync(s => s.AutoCheckUpdatesOnStartup = value);
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates) return;
        IsCheckingUpdates = true;
        UpdateStatusText = _loc.Get("Update_Checking");

        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable when result.LatestRelease is not null:
                    UpdateStatusText = $"{_loc.Get("Update_ModalTitle")}: v{result.LatestRelease.Version.ToString(3)}";
                    _coordinator.RequestUpdatePrompt(result.LatestRelease);
                    break;
                case UpdateCheckStatus.UpToDate:
                    UpdateStatusText = _loc.Get("Update_UpToDate", _updateService.CurrentVersion.ToString(3));
                    _coordinator.PublishToast(UpdateStatusText, ToastSeverity.Success);
                    break;
                case UpdateCheckStatus.NoReleasesYet:
                    UpdateStatusText = _loc.Get("Update_NoReleases");
                    _coordinator.PublishToast(UpdateStatusText, ToastSeverity.Info);
                    break;
                default:
                    UpdateStatusText = _loc.Get("Update_NetworkError");
                    _coordinator.PublishToast(UpdateStatusText, ToastSeverity.Warning);
                    break;
            }
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private void NudgeOffset(string? dir)
    {
        if (LockPosition)
        {
            StatusMessage = "ตำแหน่งถูกล็อกอยู่ ปลดล็อกก่อนปรับตำแหน่ง";
            return;
        }

        switch (dir)
        {
            case "Left": GlobalOffsetX--; break;
            case "Right": GlobalOffsetX++; break;
            case "Up": GlobalOffsetY--; break;
            case "Down": GlobalOffsetY++; break;
            case "Reset":
                GlobalOffsetX = 0;
                GlobalOffsetY = 0;
                break;
        }
    }

    [RelayCommand]
    private void BeginRecordHotkey(HotkeyItemViewModel? item)
    {
        foreach (var h in HotkeyItems) h.IsRecording = false;
        if (item is null) return;
        item.IsRecording = true;
        RecordingTarget = item;
        StatusMessage = $"กดปุ่มคีย์ลัดใหม่สำหรับ '{item.ActionLabel}' (Esc เพื่อยกเลิก)";
    }

    public async Task HandleRecordedKeyAsync(Key key, ModifierKeys modifiers)
    {
        if (RecordingTarget is null) return;

        if (key == Key.Escape)
        {
            RecordingTarget.IsRecording = false;
            RecordingTarget = null;
            StatusMessage = "ยกเลิกการตั้งปุ่มลัดแล้ว";
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
        {
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key == Key.System ? Key.F10 : key);
        var mods = HotkeyModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Windows;

        var targetAction = RecordingTarget.Action;
        RecordingTarget.IsRecording = false;
        RecordingTarget = null;

        await _coordinator.UpdateSettingsAsync(s =>
        {
            s.Hotkeys[targetAction] = new HotkeyBinding { Modifiers = mods, VirtualKey = vk, Enabled = true };
        }, rebindHotkeys: true);

        RefreshHotkeys();
        StatusMessage = "อัปเดตคีย์ลัดเรียบร้อย";
        _coordinator.PublishToast("บันทึกปุ่มคีย์ลัดใหม่แล้ว", ToastSeverity.Success);
    }

    [RelayCommand]
    private async Task ClearHotkeyAsync(HotkeyItemViewModel? item)
    {
        if (item is null) return;
        await _coordinator.UpdateSettingsAsync(s =>
        {
            s.Hotkeys[item.Action] = new HotkeyBinding { Enabled = false, VirtualKey = 0 };
        }, rebindHotkeys: true);
        RefreshHotkeys();
    }

    [RelayCommand]
    private async Task ResetDefaultHotkeysAsync()
    {
        await _coordinator.UpdateSettingsAsync(s =>
        {
            s.Hotkeys = AppSettings.CreateDefaultHotkeys();
        }, rebindHotkeys: true);
        RefreshHotkeys();
        StatusMessage = "คืนค่าปุ่มลัดเริ่มต้นทั้งหมดแล้ว (F8–F11)";
        _coordinator.PublishToast("คืนค่าปุ่มลัดเริ่มต้นแล้ว", ToastSeverity.Info);
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Process.Start(new ProcessStartInfo("explorer.exe", _logger.LogDirectory) { UseShellExecute = true });
    }

    private string FormatActionLabel(HotkeyAction action) => action switch
    {
        HotkeyAction.ToggleOverlay => _loc.Get("Hotkey_ToggleOverlay"),
        HotkeyAction.ToggleCrosshairVisibility => _loc.Get("Hotkey_ToggleCrosshairVisibility"),
        HotkeyAction.NextCrosshair => _loc.Get("Hotkey_NextCrosshair"),
        HotkeyAction.PreviousCrosshair => _loc.Get("Hotkey_PreviousCrosshair"),
        HotkeyAction.IncreaseScale => _loc.Get("Hotkey_IncreaseScale"),
        HotkeyAction.DecreaseScale => _loc.Get("Hotkey_DecreaseScale"),
        HotkeyAction.IncreaseOpacity => _loc.Get("Hotkey_IncreaseOpacity"),
        HotkeyAction.DecreaseOpacity => _loc.Get("Hotkey_DecreaseOpacity"),
        HotkeyAction.TogglePositionLock => _loc.Get("Hotkey_TogglePositionLock"),
        HotkeyAction.ResetPosition => _loc.Get("Hotkey_ResetPosition"),
        _ => action.ToString()
    };
}
