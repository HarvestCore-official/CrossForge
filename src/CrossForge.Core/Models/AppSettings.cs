namespace CrossForge.Core.Models;

public enum OverlayMode
{
    Global = 0,
    PerGame = 1,
    Manual = 2
}

public enum OverlayVisibilityRule
{
    AlwaysShow = 0,
    AutoHide = 1,
    HideWhenNotFocused = 2,
    ShowOnlyInSelectedGames = 3
}

public enum PreviewBackgroundPreset
{
    Dark = 0,
    CheckerGrid = 1,
    Midtone = 2,
    Light = 3,
    DustArena = 4,
    NightSky = 5,
    StoneWall = 6,
    GreenBox = 7,
    WarmWall = 8,
    BlueWall = 9,
    BrightSky = 10
}

/// <summary>
/// Persistent user settings stored in settings.json.
/// </summary>
public sealed class AppSettings
{
    public bool OverlayEnabled { get; set; } = true;
    public bool CrosshairVisible { get; set; } = true;
    public OverlayMode OverlayMode { get; set; } = OverlayMode.Global;
    public OverlayVisibilityRule VisibilityRule { get; set; } = OverlayVisibilityRule.AlwaysShow;
    public bool HideOnRightMouseButton { get; set; }
    public bool LockPosition { get; set; }
    public int GlobalOffsetX { get; set; }
    public int GlobalOffsetY { get; set; }
    public string? SelectedMonitorDeviceName { get; set; }
    public string Language { get; set; } = "th-TH";
    public string AppTheme { get; set; } = "CrossForgeCyan";
    public bool LaunchAtStartup { get; set; }
    public bool StartMinimizedToTray { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AutoCheckUpdatesOnStartup { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public bool ShowCompatibilityBanner { get; set; } = true;
    public PreviewBackgroundPreset PreviewBackground { get; set; } = PreviewBackgroundPreset.Dark;
    public string? ActiveProfileId { get; set; }
    public string? GlobalProfileId { get; set; }

    public Dictionary<HotkeyAction, HotkeyBinding> Hotkeys { get; set; } = CreateDefaultHotkeys();

    public static Dictionary<HotkeyAction, HotkeyBinding> CreateDefaultHotkeys() => new()
    {
        [HotkeyAction.ToggleOverlay] = new HotkeyBinding { VirtualKey = 0x77 }, // F8
        [HotkeyAction.ToggleCrosshairVisibility] = new HotkeyBinding { VirtualKey = 0x78 }, // F9
        [HotkeyAction.NextCrosshair] = new HotkeyBinding { VirtualKey = 0x79 }, // F10
        [HotkeyAction.PreviousCrosshair] = new HotkeyBinding { VirtualKey = 0x7A }, // F11
        [HotkeyAction.IncreaseScale] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x26 }, // Ctrl+Shift+Up
        [HotkeyAction.DecreaseScale] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x28 }, // Ctrl+Shift+Down
        [HotkeyAction.IncreaseOpacity] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x27 }, // Ctrl+Shift+Right
        [HotkeyAction.DecreaseOpacity] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x25 }, // Ctrl+Shift+Left
        [HotkeyAction.TogglePositionLock] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x4C }, // Ctrl+Shift+L
        [HotkeyAction.ResetPosition] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift, VirtualKey = 0x52 } // Ctrl+Shift+R
    };

    public AppSettings Clone()
    {
        var hotkeys = new Dictionary<HotkeyAction, HotkeyBinding>();
        foreach (var (action, binding) in Hotkeys)
        {
            hotkeys[action] = binding.Clone();
        }

        return new AppSettings
        {
            OverlayEnabled = OverlayEnabled,
            CrosshairVisible = CrosshairVisible,
            OverlayMode = OverlayMode,
            VisibilityRule = VisibilityRule,
            HideOnRightMouseButton = HideOnRightMouseButton,
            LockPosition = LockPosition,
            GlobalOffsetX = GlobalOffsetX,
            GlobalOffsetY = GlobalOffsetY,
            SelectedMonitorDeviceName = SelectedMonitorDeviceName,
            Language = Language,
            AppTheme = AppTheme,
            LaunchAtStartup = LaunchAtStartup,
            StartMinimizedToTray = StartMinimizedToTray,
            CloseToTray = CloseToTray,
            AutoCheckUpdatesOnStartup = AutoCheckUpdatesOnStartup,
            SkippedUpdateVersion = SkippedUpdateVersion,
            ShowCompatibilityBanner = ShowCompatibilityBanner,
            PreviewBackground = PreviewBackground,
            ActiveProfileId = ActiveProfileId,
            GlobalProfileId = GlobalProfileId,
            Hotkeys = hotkeys
        };
    }
}
