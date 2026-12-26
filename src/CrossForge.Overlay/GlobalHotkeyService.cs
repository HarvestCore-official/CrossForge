using System.ComponentModel;
using System.Runtime.InteropServices;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.Overlay.Native;

namespace CrossForge.Overlay;

/// <summary>
/// Dedicated Win32 message-only window handling global RegisterHotKey shortcuts cleanly without polling.
/// </summary>
public sealed class GlobalHotkeyService : IGlobalHotkeyService
{
    private readonly string _className = $"CrossForgeHotkeyMsgWnd_{Guid.NewGuid():N}";
    private readonly nint _hInstance = Win32OverlayNative.GetModuleHandle(null);
    private readonly Win32OverlayNative.WndProcDelegate _wndProcDelegate;
    private readonly HashSet<int> _registeredIds = [];
    private nint _hwnd;
    private bool _disposed;

    public event EventHandler<HotkeyAction>? HotkeyTriggered;

    public GlobalHotkeyService()
    {
        _wndProcDelegate = WndProc;
    }

    public void Initialize()
    {
        if (_hwnd != 0) return;

        var wc = new Win32OverlayNative.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Win32OverlayNative.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = _hInstance,
            lpszClassName = _className
        };

        if (Win32OverlayNative.RegisterClassEx(ref wc) == 0)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"RegisterClassEx for hotkey window failed ({err}).");
        }

        _hwnd = Win32OverlayNative.CreateWindowEx(
            0,
            _className,
            "CrossForge Hotkey Sink",
            0,
            0, 0, 0, 0,
            Win32OverlayNative.HWND_MESSAGE,
            0,
            _hInstance,
            0);

        if (_hwnd == 0)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"CreateWindowEx for hotkey window failed ({err}).");
        }
    }

    public IReadOnlyList<HotkeyRegistrationResult> ApplyBindings(IReadOnlyDictionary<HotkeyAction, HotkeyBinding> bindings)
    {
        if (_hwnd == 0)
        {
            Initialize();
        }

        UnregisterAll();
        var results = new List<HotkeyRegistrationResult>(bindings.Count);

        foreach (var (action, binding) in bindings)
        {
            if (!binding.Enabled || binding.IsUnassigned)
            {
                results.Add(new HotkeyRegistrationResult(action, true, null));
                continue;
            }

            uint mods = Win32OverlayNative.MOD_NOREPEAT;
            if (binding.Modifiers.HasFlag(HotkeyModifiers.Alt)) mods |= Win32OverlayNative.MOD_ALT;
            if (binding.Modifiers.HasFlag(HotkeyModifiers.Control)) mods |= Win32OverlayNative.MOD_CONTROL;
            if (binding.Modifiers.HasFlag(HotkeyModifiers.Shift)) mods |= Win32OverlayNative.MOD_SHIFT;
            if (binding.Modifiers.HasFlag(HotkeyModifiers.Windows)) mods |= Win32OverlayNative.MOD_WIN;

            int id = (int)action;
            if (Win32OverlayNative.RegisterHotKey(_hwnd, id, mods, (uint)binding.VirtualKey))
            {
                _registeredIds.Add(id);
                results.Add(new HotkeyRegistrationResult(action, true, null));
            }
            else
            {
                var err = Marshal.GetLastWin32Error();
                results.Add(new HotkeyRegistrationResult(action, false, $"Hotkey {binding.ToDisplayString()} unavailable (Win32 error {err})."));
            }
        }

        return results;
    }

    public void UnregisterAll()
    {
        if (_hwnd == 0) return;

        foreach (var id in _registeredIds)
        {
            Win32OverlayNative.UnregisterHotKey(_hwnd, id);
        }
        _registeredIds.Clear();
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == Win32OverlayNative.WM_HOTKEY)
        {
            var id = (int)wParam;
            if (Enum.IsDefined(typeof(HotkeyAction), id))
            {
                HotkeyTriggered?.Invoke(this, (HotkeyAction)id);
            }
            return 0;
        }

        return Win32OverlayNative.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        if (_hwnd != 0)
        {
            Win32OverlayNative.DestroyWindow(_hwnd);
            _hwnd = 0;
        }

        Win32OverlayNative.UnregisterClass(_className, _hInstance);
    }
}
