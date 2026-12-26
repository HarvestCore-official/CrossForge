using System.IO;
using System.Runtime.InteropServices;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using CrossForge.Infrastructure;
using CrossForge.Overlay;
using CrossForge.Overlay.Native;
using Xunit;

namespace CrossForge.Tests;

public sealed class OverlayAndMonitorTests
{
    [Fact]
    public void ComputeOverlayWindowPosition_NegativeSecondaryMonitorAndDpi_CentersAccurately()
    {
        var leftMonitor = new MonitorInfoModel(
            @"\\.\DISPLAY2", "Left 2K", false, -2560, 0, 2560, 1440, 144, 144); // 150% DPI

        var pos = MonitorService.ComputeOverlayWindowPosition(
            overlaySizePx: 120,
            targetMonitor: leftMonitor,
            anchorMode: OverlayAnchorMode.MonitorCenter,
            gameWindowRect: null,
            offsetX: 10,
            offsetY: -5);

        // Center of [-2560..0) x [0..1440) is (-1280, 720). Top-left for 120px is (-1340, 660) + (10, -5)
        Assert.Equal(-1330, pos.X);
        Assert.Equal(655, pos.Y);
        Assert.Equal(1.5f, leftMonitor.ScaleFactor, 3);
    }

    [Fact]
    public void ComputeOverlayWindowPosition_ResolutionChangeAndGameWindowCenter_TracksTarget()
    {
        var monitor1080 = new MonitorInfoModel(@"\\.\DISPLAY1", "Main", true, 0, 0, 1920, 1080, 96, 96);
        var monitor4K = new MonitorInfoModel(@"\\.\DISPLAY1", "Main", true, 0, 0, 3840, 2160, 192, 192);

        var pos1080 = MonitorService.ComputeOverlayWindowPosition(100, monitor1080, OverlayAnchorMode.MonitorCenter, null, 0, 0);
        var pos4K = MonitorService.ComputeOverlayWindowPosition(100, monitor4K, OverlayAnchorMode.MonitorCenter, null, 0, 0);

        Assert.Equal((910, 490), pos1080);
        Assert.Equal((1870, 1030), pos4K);

        var gameRect = new PixelRect(200, 100, 1480, 820); // Center = (840, 460)
        var posGame = MonitorService.ComputeOverlayWindowPosition(80, monitor1080, OverlayAnchorMode.GameWindowCenter, gameRect, 0, 0);
        Assert.Equal((800, 420), posGame);
    }

    [Fact]
    public void MonitorService_EnumeratesAtLeastOneMonitorWithValidBounds()
    {
        var svc = new MonitorService();
        var monitors = svc.GetMonitors();

        Assert.NotEmpty(monitors);
        Assert.All(monitors, m =>
        {
            Assert.True(m.Width > 0);
            Assert.True(m.Height > 0);
            Assert.True(m.DpiX >= 72);
        });
    }

    [Fact]
    public void Win32OverlayWindow_RealWindowProperties_VerifyLayeredTransparentTopMostNoActivate()
    {
        Exception? threadEx = null;
        int exStyleObserved = 0;
        nint ncHitResult = 0;
        nint mouseActResult = 0;
        bool ulwSucceeded = false;
        bool foregroundPreserved = false;
        bool visibleAfterShow = false;
        bool hiddenAfterHide = false;

        var thread = new Thread(() =>
        {
            try
            {
                var fgBefore = Win32OverlayNative.GetForegroundWindow();
                using var window = new Win32OverlayWindow();
                exStyleObserved = window.GetExtendedWindowStyles();

                ncHitResult = Win32OverlayNative.SendMessage(window.Hwnd, Win32OverlayNative.WM_NCHITTEST, 0, 0);
                mouseActResult = Win32OverlayNative.SendMessage(window.Hwnd, Win32OverlayNative.WM_MOUSEACTIVATE, 0, 0);

                using var renderer = new SkiaCrosshairRenderer();
                var model = CrosshairPresets.GetDesignerPresets()[1].Model;
                using var bmp = renderer.RenderToBitmap(model, 64, 64);

                ulwSucceeded = window.UpdateImageAndPosition(bmp, 100, 100);
                window.SetVisible(true, assertTopMost: true);
                visibleAfterShow = window.IsVisible;

                var fgAfter = Win32OverlayNative.GetForegroundWindow();
                foregroundPreserved = fgAfter == fgBefore || fgAfter != window.Hwnd;

                window.SetVisible(false);
                hiddenAfterHide = !window.IsVisible;
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.True((exStyleObserved & Win32OverlayNative.WS_EX_LAYERED) != 0, "Missing WS_EX_LAYERED");
        Assert.True((exStyleObserved & Win32OverlayNative.WS_EX_TRANSPARENT) != 0, "Missing WS_EX_TRANSPARENT (click-through)");
        Assert.True((exStyleObserved & Win32OverlayNative.WS_EX_TOPMOST) != 0, "Missing WS_EX_TOPMOST");
        Assert.True((exStyleObserved & Win32OverlayNative.WS_EX_TOOLWINDOW) != 0, "Missing WS_EX_TOOLWINDOW");
        Assert.True((exStyleObserved & Win32OverlayNative.WS_EX_NOACTIVATE) != 0, "Missing WS_EX_NOACTIVATE");
        Assert.Equal((nint)Win32OverlayNative.HTTRANSPARENT, ncHitResult);
        Assert.Equal((nint)Win32OverlayNative.MA_NOACTIVATE, mouseActResult);
        Assert.True(ulwSucceeded);
        Assert.True(foregroundPreserved);
        Assert.True(visibleAfterShow);
        Assert.True(hiddenAfterHide);
    }

    [Fact]
    public void GlobalHotkeyService_RegistersBindingsAndDetectsConflictOnSecondInstance()
    {
        Exception? threadEx = null;
        IReadOnlyList<HotkeyRegistrationResult>? firstResults = null;
        IReadOnlyList<HotkeyRegistrationResult>? conflictResults = null;

        var thread = new Thread(() =>
        {
            try
            {
                using var svc1 = new GlobalHotkeyService();
                using var svc2 = new GlobalHotkeyService();
                svc1.Initialize();
                svc2.Initialize();

                // Use high uncommon F20-F23 keys so tests don't collide with user's active F8-F11 bindings
                var testMap = new Dictionary<HotkeyAction, HotkeyBinding>
                {
                    [HotkeyAction.ToggleOverlay] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, VirtualKey = 0x83 }, // F20
                    [HotkeyAction.ToggleCrosshairVisibility] = new HotkeyBinding { Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt, VirtualKey = 0x84 } // F21
                };

                firstResults = svc1.ApplyBindings(testMap);
                conflictResults = svc2.ApplyBindings(testMap);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.NotNull(firstResults);
        Assert.All(firstResults!, r => Assert.True(r.Succeeded, r.ErrorMessage));
        Assert.NotNull(conflictResults);
        Assert.All(conflictResults!, r => Assert.False(r.Succeeded));
    }

    [Fact]
    public void OverlayController_AppliesAndHidesCleanly()
    {
        Exception? threadEx = null;
        bool visibleOn = false;
        bool visibleOff = true;

        var thread = new Thread(() =>
        {
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "CrossForgeTests", Guid.NewGuid().ToString("N"));
                var logger = new FileAppLogger(dir);
                var monitors = new MonitorService();
                using var renderer = new SkiaCrosshairRenderer();
                using var controller = new OverlayController(renderer, monitors, logger);

                var model = CrosshairPresets.GetDesignerPresets()[0].Model;
                controller.ApplyState(model, true, monitors.GetPrimaryMonitor(), OverlayAnchorMode.MonitorCenter, null, 0, 0, false);
                visibleOn = controller.IsVisible;

                controller.Hide();
                visibleOff = controller.IsVisible;

                Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(threadEx);
        Assert.True(visibleOn);
        Assert.False(visibleOff);
    }
}
