namespace CrossForge.Core.Models;

/// <summary>
/// Anchor reference used to position the crosshair overlay.
/// </summary>
public enum OverlayAnchorMode
{
    MonitorCenter = 0,
    GameWindowCenter = 1
}

/// <summary>
/// Per-game executable profile configuration for automatic crosshair switching.
/// </summary>
public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameName { get; set; } = string.Empty;
    public string ExecutableName { get; set; } = string.Empty;
    public string? ExecutableFullPath { get; set; }
    public string? CrosshairProfileId { get; set; }
    public bool AutoSwitchEnabled { get; set; } = true;
    public bool OverlayEnabled { get; set; } = true;
    public bool UseCustomPosition { get; set; }
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    public string? PreferredMonitorDeviceName { get; set; }
    public OverlayAnchorMode AnchorMode { get; set; } = OverlayAnchorMode.GameWindowCenter;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public GameProfile Clone() => new()
    {
        Id = Id,
        GameName = GameName,
        ExecutableName = ExecutableName,
        ExecutableFullPath = ExecutableFullPath,
        CrosshairProfileId = CrosshairProfileId,
        AutoSwitchEnabled = AutoSwitchEnabled,
        OverlayEnabled = OverlayEnabled,
        UseCustomPosition = UseCustomPosition,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        PreferredMonitorDeviceName = PreferredMonitorDeviceName,
        AnchorMode = AnchorMode,
        CreatedAtUtc = CreatedAtUtc,
        ModifiedAtUtc = ModifiedAtUtc
    };
}
