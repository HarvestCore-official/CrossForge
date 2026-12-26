using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.GameDetection;

/// <summary>
/// Event-driven external Windows foreground & window-position monitor using SetWinEventHook and read-only process queries.
/// Never opens game memory, injects DLLs, or bypasses anti-cheat protections.
/// </summary>
public sealed class WinEventGameDetector : IGameDetector
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int OBJID_WINDOW = 0;
    private const int CHILDID_SELF = 0;

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int GWL_STYLE = -16;
    private const int WS_CAPTION = 0x00C00000;
    private const uint DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

    private delegate void WinEventDelegate(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    private const int ProcessCacheLimit = 64;
    private readonly IAppLogger _logger;
    private readonly WinEventDelegate _winEventDelegate;
    private readonly object _cacheLock = new();
    private readonly Dictionary<uint, (string? ExePath, string ProcessName, bool ProtectedPath)> _processInfoCache = [];
    private nint _foregroundHook;
    private nint _locationHook;
    private nint _moveEndHook;
    private uint _trackedProcessId;
    private bool _livenessFallbackEnabled = true;
    private Timer? _livenessTimer;
    private ForegroundWindowInfo? _current;
    private bool _started;
    private bool _disposed;

    public ForegroundWindowInfo? CurrentForeground => _current;
    public event EventHandler<ForegroundWindowInfo?>? ForegroundChanged;
    public event EventHandler<ForegroundWindowInfo>? TrackedWindowMovedOrResized;

    public WinEventGameDetector(IAppLogger logger)
    {
        _logger = logger;
        _winEventDelegate = OnWinEvent;
    }

    public void Start()
    {
        if (_disposed || _started) return;
        _started = true;

        _foregroundHook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0,
            _winEventDelegate, 0, 0, WINEVENT_OUTOFCONTEXT);

        if (_livenessFallbackEnabled)
        {
            _livenessTimer = new Timer(OnLivenessCheck, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        }

        RefreshForegroundSnapshot(raiseEvent: true);
        _logger.Info("GameDetection", "WinEvent foreground tracker started.");
    }

    public void ConfigureTracking(bool trackWindowPosition, uint targetProcessId = 0, bool enableLivenessFallback = true)
    {
        if (_disposed) return;

        _livenessFallbackEnabled = enableLivenessFallback;
        if (_started)
        {
            if (enableLivenessFallback && _livenessTimer is null)
            {
                _livenessTimer = new Timer(OnLivenessCheck, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
            }
            else if (!enableLivenessFallback && _livenessTimer is not null)
            {
                _livenessTimer.Dispose();
                _livenessTimer = null;
            }
        }

        uint desiredPid = trackWindowPosition ? targetProcessId : 0;
        if (desiredPid == _trackedProcessId) return;

        if (_moveEndHook != 0) { UnhookWinEvent(_moveEndHook); _moveEndHook = 0; }
        if (_locationHook != 0) { UnhookWinEvent(_locationHook); _locationHook = 0; }
        _trackedProcessId = 0;

        if (!_started || desiredPid == 0) return;

        _moveEndHook = SetWinEventHook(
            EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND, 0,
            _winEventDelegate, desiredPid, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        _locationHook = SetWinEventHook(
            EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, 0,
            _winEventDelegate, desiredPid, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);

        _trackedProcessId = desiredPid;
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;

        _livenessTimer?.Dispose();
        _livenessTimer = null;

        if (_foregroundHook != 0) { UnhookWinEvent(_foregroundHook); _foregroundHook = 0; }
        if (_moveEndHook != 0) { UnhookWinEvent(_moveEndHook); _moveEndHook = 0; }
        if (_locationHook != 0) { UnhookWinEvent(_locationHook); _locationHook = 0; }
        _trackedProcessId = 0;

        lock (_cacheLock)
        {
            _processInfoCache.Clear();
        }
    }

    public IReadOnlyList<RunningProcessEntry> GetRunningWindowedProcesses()
    {
        var results = new List<RunningProcessEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.MainWindowHandle == 0 || string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                {
                    continue;
                }

                string exeName = proc.ProcessName + ".exe";
                string? exePath = TryQueryProcessImagePath((uint)proc.Id, out _);
                if (!string.IsNullOrEmpty(exePath))
                {
                    exeName = Path.GetFileName(exePath);
                }

                if (seen.Add(exeName))
                {
                    results.Add(new RunningProcessEntry(
                        (uint)proc.Id,
                        proc.ProcessName,
                        exeName,
                        exePath,
                        proc.MainWindowTitle));
                }
            }
            catch
            {
                // Ignore protected/exited processes cleanly
            }
            finally
            {
                proc.Dispose();
            }
        }

        return results.OrderBy(r => r.ExecutableName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (!_started || _disposed || hwnd == 0) return;

        if (eventType == EVENT_SYSTEM_FOREGROUND)
        {
            RefreshForegroundSnapshot(raiseEvent: true);
            return;
        }

        if (_current is not null &&
            hwnd == _current.WindowHandle &&
            idObject == OBJID_WINDOW &&
            idChild == CHILDID_SELF)
        {
            var updated = InspectWindow(hwnd);
            if (updated is not null && updated.WindowRect != _current.WindowRect)
            {
                _current = updated;
                TrackedWindowMovedOrResized?.Invoke(this, updated);
            }
        }
    }

    private void OnLivenessCheck(object? state)
    {
        if (!_started || _disposed) return;

        var fg = GetForegroundWindow();
        if (_current is null)
        {
            if (fg != 0)
            {
                RefreshForegroundSnapshot(raiseEvent: true);
            }
            return;
        }

        if (!IsWindow(_current.WindowHandle) || (fg != 0 && fg != _current.WindowHandle))
        {
            RefreshForegroundSnapshot(raiseEvent: true);
        }
    }

    private void RefreshForegroundSnapshot(bool raiseEvent)
    {
        var fg = GetForegroundWindow();
        var next = fg != 0 ? InspectWindow(fg) : null;
        _current = next;
        if (raiseEvent)
        {
            ForegroundChanged?.Invoke(this, next);
        }
    }

    private ForegroundWindowInfo? InspectWindow(nint hwnd)
    {
        if (hwnd == 0 || !IsWindow(hwnd)) return null;

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;

        string? exePath;
        string processName;
        bool protectedPath;
        lock (_cacheLock)
        {
            if (_processInfoCache.TryGetValue(pid, out var cached))
            {
                exePath = cached.ExePath;
                processName = cached.ProcessName;
                protectedPath = cached.ProtectedPath;
            }
            else
            {
                exePath = TryQueryProcessImagePath(pid, out protectedPath);
                processName = !string.IsNullOrEmpty(exePath)
                    ? Path.GetFileNameWithoutExtension(exePath)
                    : TryGetManagedProcessName(pid);

                if (_processInfoCache.Count >= ProcessCacheLimit)
                {
                    _processInfoCache.Clear();
                }
                _processInfoCache[pid] = (exePath, processName, protectedPath);
            }
        }

        string title = GetWindowTitle(hwnd);
        PixelRect rect = GetAccurateWindowRect(hwnd);
        bool minimized = IsIconic(hwnd);

        int style = (int)GetWindowLongPtr(hwnd, GWL_STYLE);
        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;

        bool coversMonitor = false;
        var hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (hMon != 0)
        {
            var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMon, ref mi))
            {
                coversMonitor = Math.Abs(rect.Left - mi.rcMonitor.Left) <= 2 &&
                                Math.Abs(rect.Top - mi.rcMonitor.Top) <= 2 &&
                                Math.Abs(rect.Right - mi.rcMonitor.Right) <= 2 &&
                                Math.Abs(rect.Bottom - mi.rcMonitor.Bottom) <= 2;
            }
        }

        bool d3dExclusive = SHQueryUserNotificationState(out int quns) == 0 && quns == QUNS_RUNNING_D3D_FULL_SCREEN;
        bool borderlessOrFullscreen = !minimized && coversMonitor && !hasCaption;

        return new ForegroundWindowInfo(
            hwnd,
            pid,
            processName,
            exePath,
            title,
            rect,
            minimized,
            borderlessOrFullscreen,
            d3dExclusive,
            protectedPath);
    }

    private static string? TryQueryProcessImagePath(uint pid, out bool accessDenied)
    {
        accessDenied = false;
        nint hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == 0)
        {
            accessDenied = Marshal.GetLastWin32Error() == 5; // ERROR_ACCESS_DENIED
            return null;
        }

        try
        {
            var sb = new StringBuilder(512);
            int size = sb.Capacity;
            return QueryFullProcessImageName(hProc, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    private static string TryGetManagedProcessName(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return $"PID_{pid}";
        }
    }

    private static string GetWindowTitle(nint hwnd)
    {
        int len = GetWindowTextLength(hwnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        _ = GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static PixelRect GetAccurateWindowRect(nint hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0 &&
            dwmRect.Right > dwmRect.Left && dwmRect.Bottom > dwmRect.Top)
        {
            return new PixelRect(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
        }

        if (GetWindowRect(hwnd, out RECT wr))
        {
            return new PixelRect(wr.Left, wr.Top, wr.Right, wr.Bottom);
        }

        return default;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hWinEventHook);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);
}
