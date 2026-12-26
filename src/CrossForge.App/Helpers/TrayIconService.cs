using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CrossForge.App.Helpers;

public sealed record TrayMenuSnapshot(
    bool OverlayEnabled,
    bool CrosshairVisible,
    string ActiveProfileName,
    string Language);

/// <summary>
/// Pure Win32 Shell_NotifyIcon system tray icon service with live status menu items and zero WinForms dependency.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int WmTrayCallback = 0x8001;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;
    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint MfChecked = 0x00000008;
    private const uint MfGrayed = 0x00000001;
    private const uint MfsDefault = 0x00001000;
    private const uint MiimState = 0x00000001;

    private readonly HwndSource _hwndSource;
    private readonly int _taskbarCreatedMessage;
    private string _lastTooltip = "CrossForge — Crosshair Overlay";
    private nint _hIcon;
    private bool _ownsIcon;
    private bool _initialized;
    private int _initializeAttemptCount;
    private bool _added;
    private bool _disposed;

    public bool IsInitialized => _initialized;
    public int InitializeAttemptCount => _initializeAttemptCount;
    public bool IsAdded => _added;
    public bool IsDisposed => _disposed;
    public Func<TrayMenuSnapshot>? StateProvider { get; set; }

    public event EventHandler? ShowWindowRequested;
    public event EventHandler? ToggleOverlayRequested;
    public event EventHandler? ToggleVisibilityRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        var parameters = new HwndSourceParameters($"CrossForgeTraySink_{Guid.NewGuid():N}")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = 0
        };
        _hwndSource = new HwndSource(parameters);
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        _hwndSource.AddHook(WndProc);
        (_hIcon, _ownsIcon) = LoadCrossForgeIcon();
    }

    public void Initialize(string tooltip = "CrossForge — Crosshair Overlay")
    {
        if (_disposed || _initialized) return;
        _initialized = true;
        _initializeAttemptCount++;
        _lastTooltip = TruncateTip(tooltip);
        _added = AddNotifyIcon(_lastTooltip);
    }

    private bool AddNotifyIcon(string tooltip)
    {
        var data = CreateNotifyIconData();
        data.uFlags = NifMessage | NifIcon | NifTip;
        data.uCallbackMessage = WmTrayCallback;
        data.hIcon = _hIcon;
        data.szTip = TruncateTip(tooltip);
        return Shell_NotifyIcon(NimAdd, ref data);
    }

    public void UpdateTooltip(string tooltip)
    {
        if (_disposed) return;
        _lastTooltip = TruncateTip(tooltip);
        if (!_added) return;

        var data = CreateNotifyIconData();
        data.uFlags = NifTip;
        data.szTip = _lastTooltip;
        Shell_NotifyIcon(NimModify, ref data);
    }

    public void SimulateDoubleClick() => ShowWindowRequested?.Invoke(this, EventArgs.Empty);
    public void SimulateOpenSettings() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    public void SimulateExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage && !_disposed)
        {
            _added = AddNotifyIcon(_lastTooltip);
            handled = true;
            return 0;
        }

        if (msg == WmTrayCallback)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonDblClk)
            {
                ShowWindowRequested?.Invoke(this, EventArgs.Empty);
                handled = true;
            }
            else if (mouseMsg == WmRButtonUp)
            {
                ShowNativePopupMenu();
                handled = true;
            }
        }
        return 0;
    }

    private void ShowNativePopupMenu()
    {
        var snap = StateProvider?.Invoke() ?? new TrayMenuSnapshot(true, true, "-", "th-TH");
        bool isEn = string.Equals(snap.Language, "en-US", StringComparison.OrdinalIgnoreCase);

        nint menu = CreatePopupMenu();
        if (menu == 0) return;

        try
        {
            string openText = isEn ? "Open CrossForge" : "เปิด CrossForge";
            string overlayText = isEn
                ? (snap.OverlayEnabled ? "Overlay: Enabled (Disable)" : "Overlay: Disabled (Enable)")
                : (snap.OverlayEnabled ? "ปิด Overlay (เปิดอยู่)" : "เปิด Overlay (ปิดอยู่)");
            string visText = isEn
                ? (snap.CrosshairVisible ? "Crosshair: Shown (Hide)" : "Crosshair: Hidden (Show)")
                : (snap.CrosshairVisible ? "ซ่อน Crosshair (แสดงอยู่)" : "แสดง Crosshair (ซ่อนอยู่)");
            string profileText = isEn
                ? $"Current Profile: {snap.ActiveProfileName}"
                : $"โปรไฟล์ปัจจุบัน: {snap.ActiveProfileName}";
            string settingsText = isEn ? "Settings" : "ตั้งค่า";
            string exitText = isEn ? "Exit CrossForge" : "ออกจาก CrossForge";

            AppendMenu(menu, MfString, 1, openText);
            SetMenuDefaultItem(menu, 1, false);
            AppendMenu(menu, MfSeparator, 0, null);
            AppendMenu(menu, MfString | (snap.OverlayEnabled ? MfChecked : 0u), 2, overlayText);
            AppendMenu(menu, MfString | (snap.CrosshairVisible ? MfChecked : 0u), 3, visText);
            AppendMenu(menu, MfString | MfGrayed, 4, profileText);
            AppendMenu(menu, MfSeparator, 0, null);
            AppendMenu(menu, MfString, 5, settingsText);
            AppendMenu(menu, MfSeparator, 0, null);
            AppendMenu(menu, MfString, 6, exitText);

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwndSource.Handle);
            int cmd = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton, pt.X, pt.Y, _hwndSource.Handle, 0);
            switch (cmd)
            {
                case 1: ShowWindowRequested?.Invoke(this, EventArgs.Empty); break;
                case 2: ToggleOverlayRequested?.Invoke(this, EventArgs.Empty); break;
                case 3: ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty); break;
                case 5: OpenSettingsRequested?.Invoke(this, EventArgs.Empty); break;
                case 6: ExitRequested?.Invoke(this, EventArgs.Empty); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static string TruncateTip(string tip) =>
        tip.Length > 120 ? tip[..120] : tip;

    private static (nint Handle, bool Owns) LoadCrossForgeIcon()
    {
        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/CrossForge.App;component/Assets/CrossForge.ico", UriKind.Absolute));
            if (streamInfo?.Stream is not null)
            {
                using var ms = new MemoryStream();
                streamInfo.Stream.CopyTo(ms);
                var bytes = ms.ToArray();
                var hIcon = CreateIconFromIcoBytes(bytes, 32);
                if (hIcon != 0)
                {
                    return (hIcon, true);
                }
            }
        }
        catch
        {
            // Fall through to executable icon / default icon
        }

        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exePath))
        {
            var icon = ExtractIcon(0, exePath, 0);
            if (icon != 0 && icon != 1)
            {
                return (icon, true);
            }
        }

        return (LoadIcon(0, new nint(32512)), false); // IDI_APPLICATION
    }

    private static nint CreateIconFromIcoBytes(byte[] icoBytes, int preferredSize)
    {
        if (icoBytes.Length < 22) return 0;
        ushort count = BitConverter.ToUInt16(icoBytes, 4);
        if (count == 0) return 0;

        int bestOffset = 0;
        int bestLength = 0;
        int bestScore = int.MaxValue;

        for (int i = 0; i < count; i++)
        {
            int entryPos = 6 + i * 16;
            if (entryPos + 16 > icoBytes.Length) break;

            int w = icoBytes[entryPos] == 0 ? 256 : icoBytes[entryPos];
            int size = BitConverter.ToInt32(icoBytes, entryPos + 8);
            int offset = BitConverter.ToInt32(icoBytes, entryPos + 12);
            if (offset < 0 || size <= 0 || offset + size > icoBytes.Length) continue;

            int score = Math.Abs(w - preferredSize);
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = offset;
                bestLength = size;
            }
        }

        if (bestLength <= 0) return 0;

        var slice = new byte[bestLength];
        Buffer.BlockCopy(icoBytes, bestOffset, slice, 0, bestLength);
        return CreateIconFromResourceEx(slice, (uint)slice.Length, true, 0x00030000, preferredSize, preferredSize, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_added)
        {
            var data = CreateNotifyIconData();
            Shell_NotifyIcon(NimDelete, ref data);
            _added = false;
        }

        if (_ownsIcon && _hIcon != 0)
        {
            DestroyIcon(_hIcon);
            _hIcon = 0;
        }

        _hwndSource.Dispose();
    }

    private NOTIFYICONDATA CreateNotifyIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwndSource.Handle,
        uID = 1,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string lpString);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint ExtractIcon(nint hInst, string lpszExeFileName, uint nIconIndex);

    [DllImport("user32.dll")]
    private static extern nint LoadIcon(nint hInstance, nint lpIconName);

    [DllImport("user32.dll")]
    private static extern nint CreateIconFromResourceEx(byte[] pbIconBits, uint cbIconBits, [MarshalAs(UnmanagedType.Bool)] bool fIcon, uint dwVersion, int cxDesired, int cyDesired, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuDefaultItem(nint hMenu, uint uItem, [MarshalAs(UnmanagedType.Bool)] bool fByPos);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(nint hMenu, uint fuFlags, int x, int y, nint hwnd, nint lptpm);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);
}
