using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CrossForge.Overlay.Native;
using SkiaSharp;

namespace CrossForge.Overlay;

/// <summary>
/// Pure Win32 WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE overlay window.
/// Commits premultiplied BGRA8888 bitmaps via UpdateLayeredWindow without stealing focus or accepting input.
/// </summary>
public sealed class Win32OverlayWindow : IDisposable
{
    private const nuint DynamicTimerId = 1001;
    private readonly string _className = $"CrossForgeOverlayWnd_{Guid.NewGuid():N}";
    private readonly nint _hInstance = Win32OverlayNative.GetModuleHandle(null);

    private readonly Win32OverlayNative.WndProcDelegate _wndProcDelegate;
    private nint _hwnd;
    private bool _disposed;
    private bool _timerActive;
    private int _currentX;
    private int _currentY;
    private int _currentSize = 64;
    private bool _isVisible;

    public nint Hwnd => _hwnd;
    public bool IsVisible => _isVisible;

    public event EventHandler? DisplayOrDpiChanged;
    public event EventHandler? DynamicTick;

    public Win32OverlayWindow()
    {
        _wndProcDelegate = WndProc;
        CreateNativeWindow();
    }

    private void CreateNativeWindow()
    {
        var wndClass = new Win32OverlayNative.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Win32OverlayNative.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = _hInstance,
            lpszClassName = _className
        };

        var atom = Win32OverlayNative.RegisterClassEx(ref wndClass);
        if (atom == 0)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"RegisterClassEx failed with error {err}.");
        }

        const int exStyle =
            Win32OverlayNative.WS_EX_LAYERED |
            Win32OverlayNative.WS_EX_TRANSPARENT |
            Win32OverlayNative.WS_EX_TOPMOST |
            Win32OverlayNative.WS_EX_TOOLWINDOW |
            Win32OverlayNative.WS_EX_NOACTIVATE;

        _hwnd = Win32OverlayNative.CreateWindowEx(
            exStyle,
            _className,
            "CrossForge Overlay",
            Win32OverlayNative.WS_POPUP,
            0,
            0,
            _currentSize,
            _currentSize,
            0,
            0,
            _hInstance,
            0);

        if (_hwnd == 0)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"CreateWindowEx failed with error {err}.");
        }
    }

    public int GetExtendedWindowStyles()
    {
        if (_hwnd == 0) return 0;
        return (int)Win32OverlayNative.GetWindowLongPtr(_hwnd, Win32OverlayNative.GWL_EXSTYLE);
    }

    public bool UpdateImageAndPosition(SKBitmap bitmap, int x, int y)
    {
        if (_disposed || _hwnd == 0) return false;
        if (bitmap.ColorType != SKColorType.Bgra8888 || bitmap.AlphaType != SKAlphaType.Premul)
        {
            throw new ArgumentException("Bitmap must be BGRA8888 Premul for UpdateLayeredWindow.", nameof(bitmap));
        }

        _currentX = x;
        _currentY = y;
        _currentSize = bitmap.Width;

        var screenDc = Win32OverlayNative.GetDC(0);
        var memDc = Win32OverlayNative.CreateCompatibleDC(screenDc);
        nint hBitmap = 0;
        nint oldBitmap = 0;

        try
        {
            var bmi = new Win32OverlayNative.BITMAPINFO
            {
                bmiHeader = new Win32OverlayNative.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Win32OverlayNative.BITMAPINFOHEADER>(),
                    biWidth = bitmap.Width,
                    biHeight = -bitmap.Height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = Win32OverlayNative.BI_RGB,
                    biSizeImage = (uint)(bitmap.Width * bitmap.Height * 4)
                }
            };

            hBitmap = Win32OverlayNative.CreateDIBSection(screenDc, ref bmi, Win32OverlayNative.DIB_RGB_COLORS, out var bitsPtr, 0, 0);
            if (hBitmap == 0 || bitsPtr == 0)
            {
                return false;
            }

            var bytes = bitmap.GetPixelSpan();
            var rented = ArrayPool<byte>.Shared.Rent(bytes.Length);
            try
            {
                bytes.CopyTo(rented);
                Marshal.Copy(rented, 0, bitsPtr, bytes.Length);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }

            oldBitmap = Win32OverlayNative.SelectObject(memDc, hBitmap);

            var dstPoint = new Win32OverlayNative.POINT { X = x, Y = y };
            var size = new Win32OverlayNative.SIZE { CX = bitmap.Width, CY = bitmap.Height };
            var srcPoint = new Win32OverlayNative.POINT { X = 0, Y = 0 };
            var blend = new Win32OverlayNative.BLENDFUNCTION
            {
                BlendOp = Win32OverlayNative.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Win32OverlayNative.AC_SRC_ALPHA
            };

            return Win32OverlayNative.UpdateLayeredWindow(
                _hwnd,
                screenDc,
                ref dstPoint,
                ref size,
                memDc,
                ref srcPoint,
                0,
                ref blend,
                Win32OverlayNative.ULW_ALPHA);
        }
        finally
        {
            if (oldBitmap != 0) Win32OverlayNative.SelectObject(memDc, oldBitmap);
            if (hBitmap != 0) Win32OverlayNative.DeleteObject(hBitmap);
            if (memDc != 0) Win32OverlayNative.DeleteDC(memDc);
            if (screenDc != 0) Win32OverlayNative.ReleaseDC(0, screenDc);
        }
    }

    public void MoveTopMost(int x, int y)
    {
        if (_disposed || _hwnd == 0) return;
        if (_currentX == x && _currentY == y) return;

        _currentX = x;
        _currentY = y;
        Win32OverlayNative.SetWindowPos(
            _hwnd,
            Win32OverlayNative.HWND_TOPMOST,
            x,
            y,
            0,
            0,
            Win32OverlayNative.SWP_NOSIZE | Win32OverlayNative.SWP_NOACTIVATE | Win32OverlayNative.SWP_NOOWNERZORDER);
    }

    public void SetVisible(bool visible, bool assertTopMost = true)
    {
        if (_disposed || _hwnd == 0) return;

        if (visible)
        {
            if (_isVisible && !assertTopMost) return;
            uint flags = Win32OverlayNative.SWP_NOMOVE | Win32OverlayNative.SWP_NOSIZE |
                         Win32OverlayNative.SWP_NOACTIVATE | Win32OverlayNative.SWP_SHOWWINDOW |
                         Win32OverlayNative.SWP_NOOWNERZORDER;

            var insertAfter = assertTopMost ? Win32OverlayNative.HWND_TOPMOST : _hwnd;
            if (!assertTopMost) flags |= Win32OverlayNative.SWP_NOZORDER;

            Win32OverlayNative.SetWindowPos(_hwnd, insertAfter, 0, 0, 0, 0, flags);
            _isVisible = true;
        }
        else if (_isVisible)
        {
            Win32OverlayNative.ShowWindow(_hwnd, Win32OverlayNative.SW_HIDE);
            _isVisible = false;
        }
    }

    public void EnsureTopMost()
    {
        if (_disposed || _hwnd == 0 || !_isVisible) return;
        Win32OverlayNative.SetWindowPos(
            _hwnd,
            Win32OverlayNative.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            Win32OverlayNative.SWP_NOMOVE | Win32OverlayNative.SWP_NOSIZE | Win32OverlayNative.SWP_NOACTIVATE | Win32OverlayNative.SWP_NOOWNERZORDER);
    }

    public void SetDynamicTimerEnabled(bool enabled, uint intervalMs = 33)
    {
        if (_disposed || _hwnd == 0) return;

        if (enabled && !_timerActive)
        {
            Win32OverlayNative.SetTimer(_hwnd, DynamicTimerId, intervalMs, 0);
            _timerActive = true;
        }
        else if (!enabled && _timerActive)
        {
            Win32OverlayNative.KillTimer(_hwnd, DynamicTimerId);
            _timerActive = false;
        }
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win32OverlayNative.WM_MOUSEACTIVATE:
                return Win32OverlayNative.MA_NOACTIVATE;

            case Win32OverlayNative.WM_NCHITTEST:
                return Win32OverlayNative.HTTRANSPARENT;

            case Win32OverlayNative.WM_DISPLAYCHANGE:
            case Win32OverlayNative.WM_DPICHANGED:
                DisplayOrDpiChanged?.Invoke(this, EventArgs.Empty);
                return 0;

            case Win32OverlayNative.WM_TIMER:
                if (wParam == (nint)DynamicTimerId)
                {
                    DynamicTick?.Invoke(this, EventArgs.Empty);
                }
                return 0;

            default:
                return Win32OverlayNative.DefWindowProc(hWnd, msg, wParam, lParam);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hwnd != 0)
        {
            if (_timerActive)
            {
                Win32OverlayNative.KillTimer(_hwnd, DynamicTimerId);
                _timerActive = false;
            }
            Win32OverlayNative.DestroyWindow(_hwnd);
            _hwnd = 0;
        }

        Win32OverlayNative.UnregisterClass(_className, _hInstance);
    }
}
