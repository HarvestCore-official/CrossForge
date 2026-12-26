namespace CrossForge.Core.Models;

/// <summary>
/// Physical screen bounds and DPI metadata for a display monitor.
/// </summary>
public sealed record MonitorInfoModel(
    string DeviceName,
    string FriendlyName,
    bool IsPrimary,
    int Left,
    int Top,
    int Width,
    int Height,
    uint DpiX,
    uint DpiY)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public float ScaleFactor => DpiX > 0 ? DpiX / 96.0f : 1.0f;
    public string ResolutionLabel => $"{Width} x {Height} ({Math.Round(ScaleFactor * 100)}%)";
    public override string ToString() => FriendlyName;
}

/// <summary>
/// Simple physical pixel rectangle.
/// </summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;
}

/// <summary>
/// Metadata observed for the active Windows foreground window using documented Win32 APIs only.
/// </summary>
public sealed record ForegroundWindowInfo(
    nint WindowHandle,
    uint ProcessId,
    string ProcessName,
    string? ExecutablePath,
    string WindowTitle,
    PixelRect WindowRect,
    bool IsMinimized,
    bool IsBorderlessOrFullscreenCandidate,
    bool IsExclusiveFullscreenLikely,
    bool IsProcessPathProtected);

/// <summary>
/// Lightweight running window entry presented in the Game Profiles picker.
/// </summary>
public sealed record RunningProcessEntry(
    uint ProcessId,
    string ProcessName,
    string ExecutableName,
    string? ExecutablePath,
    string WindowTitle);
