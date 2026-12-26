using System.Runtime.InteropServices;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.Overlay.Native;

namespace CrossForge.Overlay;

/// <summary>
/// Enumerates physical displays, per-monitor DPI scaling, and resolves exact pixel overlay anchor coordinates.
/// </summary>
public sealed class MonitorService : IMonitorService
{
    public IReadOnlyList<MonitorInfoModel> GetMonitors()
    {
        var monitors = new List<MonitorInfoModel>();
        int index = 1;

        bool Callback(nint hMonitor, nint hdc, ref Win32OverlayNative.RECT rect, nint data)
        {
            var info = new Win32OverlayNative.MONITORINFOEX
            {
                cbSize = (uint)Marshal.SizeOf<Win32OverlayNative.MONITORINFOEX>()
            };

            if (Win32OverlayNative.GetMonitorInfo(hMonitor, ref info))
            {
                uint dpiX = 96;
                uint dpiY = 96;
                try
                {
                    if (Win32OverlayNative.GetDpiForMonitor(hMonitor, Win32OverlayNative.MDT_EFFECTIVE_DPI, out var dx, out var dy) == 0)
                    {
                        dpiX = dx;
                        dpiY = dy;
                    }
                }
                catch
                {
                    // Fallback to 96 DPI on pre-Win8.1 or restricted hosts
                }

                bool isPrimary = (info.dwFlags & Win32OverlayNative.MONITORINFOF_PRIMARY) != 0;
                int w = info.rcMonitor.Right - info.rcMonitor.Left;
                int h = info.rcMonitor.Bottom - info.rcMonitor.Top;
                string device = string.IsNullOrWhiteSpace(info.szDevice) ? $"DISPLAY{index}" : info.szDevice;
                string friendly = isPrimary
                    ? $"Display {index} (Primary) - {w}x{h} @ {Math.Round(dpiX / 96.0 * 100)}%"
                    : $"Display {index} - {w}x{h} @ {Math.Round(dpiX / 96.0 * 100)}%";

                monitors.Add(new MonitorInfoModel(
                    device,
                    friendly,
                    isPrimary,
                    info.rcMonitor.Left,
                    info.rcMonitor.Top,
                    w,
                    h,
                    dpiX,
                    dpiY));

                index++;
            }

            return true;
        }

        Win32OverlayNative.EnumDisplayMonitors(0, 0, Callback, 0);
        return monitors;
    }

    public MonitorInfoModel? GetPrimaryMonitor()
    {
        var all = GetMonitors();
        return all.FirstOrDefault(m => m.IsPrimary) ?? all.FirstOrDefault();
    }

    public MonitorInfoModel? FindMonitorByDeviceName(string? deviceName)
    {
        var all = GetMonitors();
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return all.FirstOrDefault(m => m.IsPrimary) ?? all.FirstOrDefault();
        }

        return all.FirstOrDefault(m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
               ?? all.FirstOrDefault(m => m.IsPrimary)
               ?? all.FirstOrDefault();
    }

    public MonitorInfoModel? FindMonitorContainingPoint(int x, int y)
    {
        var all = GetMonitors();
        var match = all.FirstOrDefault(m => x >= m.Left && x < m.Right && y >= m.Top && y < m.Bottom);
        return match ?? GetPrimaryMonitor();
    }

    /// <summary>
    /// Computes physical top-left window position for a centered square overlay window.
    /// Pure function for deterministic multi-monitor, DPI, and game-window-center verification.
    /// </summary>
    public static (int X, int Y) ComputeOverlayWindowPosition(
        int overlaySizePx,
        MonitorInfoModel targetMonitor,
        OverlayAnchorMode anchorMode,
        PixelRect? gameWindowRect,
        int offsetX,
        int offsetY)
    {
        int centerX;
        int centerY;

        if (anchorMode == OverlayAnchorMode.GameWindowCenter &&
            gameWindowRect is { Width: > 0, Height: > 0 } rect)
        {
            centerX = rect.CenterX;
            centerY = rect.CenterY;
        }
        else
        {
            centerX = targetMonitor.Left + (targetMonitor.Width / 2);
            centerY = targetMonitor.Top + (targetMonitor.Height / 2);
        }

        int topLeftX = centerX - (overlaySizePx / 2) + offsetX;
        int topLeftY = centerY - (overlaySizePx / 2) + offsetY;
        return (topLeftX, topLeftY);
    }
}
