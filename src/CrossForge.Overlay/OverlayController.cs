using System.IO;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using CrossForge.Overlay.Native;
using Microsoft.Win32;

namespace CrossForge.Overlay;

/// <summary>
/// Orchestrates Win32 overlay rendering, zero-allocation dirty-state caching, multi-monitor positioning, and passive optional dynamic/RMB hide behavior.
/// </summary>
public sealed class OverlayController : IOverlayController
{
    private readonly record struct RenderSignature(
        CrosshairShapeMode ShapeMode,
        string ColorHex,
        float MasterOpacity,
        float Scale,
        float RotationDegrees,
        bool DotEnabled,
        float DotOpacity,
        float DotThickness,
        bool DotCircular,
        bool OutlineEnabled,
        float OutlineOpacity,
        float OutlineThickness,
        string OutlineColorHex,
        int InnerHash,
        int OuterHash,
        int ShapeHash,
        bool FadeWithExpansion,
        string CustomImagePath,
        bool CustomUseTint,
        string CustomTintColorHex,
        float CustomBaseSize,
        long CustomImageStamp,
        float DpiScale,
        float DynamicSpreadPx,
        int Size);

    private readonly SkiaCrosshairRenderer _renderer;
    private readonly IMonitorService _monitorService;
    private readonly IAppLogger _logger;
    private Win32OverlayWindow? _window;
    private SynchronizationContext? _uiContext;
    private bool _subscribedDisplayEvents;

    private CrosshairModel? _currentModel;
    private RenderSignature? _lastModelSignature;
    private RenderSignature? _lastRenderSignature;
    private MonitorInfoModel? _currentMonitor;
    private OverlayAnchorMode _currentAnchorMode;
    private PixelRect? _currentGameRect;
    private int _currentOffsetX;
    private int _currentOffsetY;
    private bool _logicalShouldShow;
    private bool _hideOnRightMouseButton;

    private bool _rmbHidden;
    private float _dynamicSpreadPx;
    private bool _disposed;

    public bool IsVisible => _window?.IsVisible ?? false;
    public nint OverlayWindowHandle => _window?.Hwnd ?? 0;
    public string? LastCompatibilityNotice { get; private set; }

    public event EventHandler? DisplayEnvironmentChanged;

    public OverlayController(SkiaCrosshairRenderer renderer, IMonitorService monitorService, IAppLogger logger)
    {
        _renderer = renderer;
        _monitorService = monitorService;
        _logger = logger;
    }

    public void Initialize()
    {
        if (_window is not null) return;

        _uiContext = SynchronizationContext.Current;
        _window = new Win32OverlayWindow();
        _window.DisplayOrDpiChanged += OnDisplayOrDpiChanged;
        _window.DynamicTick += OnDynamicTick;
        if (!_subscribedDisplayEvents)
        {
            SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
            _subscribedDisplayEvents = true;
        }
        _logger.Info("Overlay", $"Win32 layered overlay initialized (HWND=0x{_window.Hwnd:X}).");
    }

    public void ApplyState(
        CrosshairModel? model,
        bool shouldShow,
        MonitorInfoModel? targetMonitor,
        OverlayAnchorMode anchorMode,
        PixelRect? gameWindowRect,
        int offsetX,
        int offsetY,
        bool hideOnRightMouseButton)
    {
        if (_disposed) return;
        if (_window is null) Initialize();

        if (model is null)
        {
            _currentModel = null;
            _lastModelSignature = null;
        }
        else
        {
            var incomingSig = BuildSignature(model, 1f, 0f, 0);
            if (_currentModel is null || _lastModelSignature != incomingSig)
            {
                _currentModel = model.Clone();
                _lastModelSignature = incomingSig;
            }
        }

        _logicalShouldShow = shouldShow && model is not null;
        _currentMonitor = targetMonitor ?? _monitorService.GetPrimaryMonitor();
        _currentAnchorMode = anchorMode;
        _currentGameRect = gameWindowRect;
        _currentOffsetX = offsetX;
        _currentOffsetY = offsetY;
        _hideOnRightMouseButton = hideOnRightMouseButton;

        if (!_logicalShouldShow || _currentModel is null || _currentMonitor is null)
        {
            _window?.SetDynamicTimerEnabled(false);
            _window?.SetVisible(false);
            _rmbHidden = false;
            _dynamicSpreadPx = 0f;
            return;
        }

        bool needsTimer = hideOnRightMouseButton || _currentModel.DynamicEffects.ManualDynamicEnabled;
        _window?.SetDynamicTimerEnabled(needsTimer, 33);

        RenderAndPosition(forceRedraw: false);
    }

    public void RefreshMonitors()
    {
        if (_disposed || _window is null || !_logicalShouldShow) return;
        _currentMonitor = _monitorService.FindMonitorByDeviceName(_currentMonitor?.DeviceName);
        RenderAndPosition(forceRedraw: true);
    }

    public void Hide()
    {
        _logicalShouldShow = false;
        _window?.SetDynamicTimerEnabled(false);
        _window?.SetVisible(false);
    }

    private void RenderAndPosition(bool forceRedraw)
    {
        if (_window is null || _currentModel is null || _currentMonitor is null) return;

        if (_rmbHidden)
        {
            _window.SetVisible(false);
            return;
        }

        float dpiScale = _currentMonitor.ScaleFactor;
        int size = _renderer.CalculateRequiredOverlaySize(_currentModel, dpiScale, _dynamicSpreadPx);
        var (x, y) = MonitorService.ComputeOverlayWindowPosition(
            size,
            _currentMonitor,
            _currentAnchorMode,
            _currentGameRect,
            _currentOffsetX,
            _currentOffsetY);

        var sig = BuildSignature(_currentModel, dpiScale, _dynamicSpreadPx, size);
        if (forceRedraw || _lastRenderSignature != sig)
        {
            using var bitmap = _renderer.RenderToBitmap(_currentModel, size, size, dpiScale, _dynamicSpreadPx);
            bool updated = _window.UpdateImageAndPosition(bitmap, x, y);
            if (!updated)
            {
                _logger.Warn("Overlay", "UpdateLayeredWindow returned false.");
            }
            _lastRenderSignature = sig;
        }
        else
        {
            _window.MoveTopMost(x, y);
        }

        _window.SetVisible(true, assertTopMost: true);
    }

    private static RenderSignature BuildSignature(CrosshairModel model, float dpiScale, float dynamicSpreadPx, int size)
    {
        var innerHash = HashCode.Combine(
            model.InnerLines.Enabled,
            model.InnerLines.Opacity,
            model.InnerLines.HorizontalLength,
            model.InnerLines.VerticalLength,
            model.InnerLines.IndependentLengths,
            model.InnerLines.Thickness,
            model.InnerLines.Offset);

        var outerHash = HashCode.Combine(
            model.OuterLines.Enabled,
            model.OuterLines.Opacity,
            model.OuterLines.HorizontalLength,
            model.OuterLines.VerticalLength,
            model.OuterLines.IndependentLengths,
            model.OuterLines.Thickness,
            model.OuterLines.Offset);

        var shapeHash = HashCode.Combine(
            model.ShapeGeometry.Radius,
            model.ShapeGeometry.Thickness,
            model.ShapeGeometry.Gap,
            model.ShapeGeometry.CornerRadius,
            model.ShapeGeometry.Filled);

        long customStamp = 0;
        if (model.ShapeMode == CrosshairShapeMode.CustomImage && !string.IsNullOrWhiteSpace(model.CustomImage.ImagePath))
        {
            try
            {
                customStamp = File.Exists(model.CustomImage.ImagePath)
                    ? File.GetLastWriteTimeUtc(model.CustomImage.ImagePath).Ticks
                    : 0L;
            }
            catch
            {
                customStamp = 0L;
            }
        }

        return new RenderSignature(
            model.ShapeMode,
            model.ColorHex,
            model.MasterOpacity,
            model.Scale,
            model.RotationDegrees,
            model.CenterDot.Enabled,
            model.CenterDot.Opacity,
            model.CenterDot.Thickness,
            model.CenterDot.IsCircular,
            model.Outline.Enabled,
            model.Outline.Opacity,
            model.Outline.Thickness,
            model.Outline.ColorHex,
            innerHash,
            outerHash,
            shapeHash,
            model.DynamicEffects.FadeWithExpansion,
            model.CustomImage.ImagePath,
            model.CustomImage.UseTint,
            model.CustomImage.TintColorHex,
            model.CustomImage.BaseSize,
            customStamp,
            dpiScale,
            dynamicSpreadPx,
            size);
    }

    private void OnDynamicTick(object? sender, EventArgs e)
    {
        if (_disposed || !_logicalShouldShow || _currentModel is null || _window is null)
        {
            return;
        }

        bool stateChanged = false;

        if (_hideOnRightMouseButton)
        {
            bool rmbDown = (Win32OverlayNative.GetAsyncKeyState(Win32OverlayNative.VK_RBUTTON) & 0x8000) != 0;
            if (rmbDown != _rmbHidden)
            {
                _rmbHidden = rmbDown;
                stateChanged = true;
            }
        }
        else if (_rmbHidden)
        {
            _rmbHidden = false;
            stateChanged = true;
        }

        if (_currentModel.DynamicEffects.ManualDynamicEnabled && !_rmbHidden)
        {
            bool lmbDown = _currentModel.DynamicEffects.ExpandOnLeftClick &&
                           (Win32OverlayNative.GetAsyncKeyState(Win32OverlayNative.VK_LBUTTON) & 0x8000) != 0;

            float targetSpread = lmbDown ? Math.Clamp(_currentModel.DynamicEffects.ExpansionPixels, 0f, 30f) : 0f;
            float step = Math.Max(0.5f, _currentModel.DynamicEffects.RecoverySpeed * 0.033f);

            if (lmbDown)
            {
                if (MathF.Abs(_dynamicSpreadPx - targetSpread) > 0.1f)
                {
                    _dynamicSpreadPx = targetSpread;
                    stateChanged = true;
                }
            }
            else if (_dynamicSpreadPx > 0.05f)
            {
                _dynamicSpreadPx = MathF.Max(0f, _dynamicSpreadPx - step);
                stateChanged = true;
            }
        }
        else if (_dynamicSpreadPx > 0.05f)
        {
            _dynamicSpreadPx = 0f;
            stateChanged = true;
        }

        if (stateChanged)
        {
            RenderAndPosition(forceRedraw: false);
        }
    }

    private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        if (_uiContext is not null && SynchronizationContext.Current != _uiContext)
        {
            _uiContext.Post(_ => OnDisplayOrDpiChanged(this, EventArgs.Empty), null);
        }
        else
        {
            OnDisplayOrDpiChanged(this, EventArgs.Empty);
        }
    }

    private void OnDisplayOrDpiChanged(object? sender, EventArgs e)
    {
        _lastRenderSignature = null;
        RefreshMonitors();
        DisplayEnvironmentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_subscribedDisplayEvents)
        {
            SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
            _subscribedDisplayEvents = false;
        }
        if (_window is not null)
        {
            _window.DisplayOrDpiChanged -= OnDisplayOrDpiChanged;
            _window.DynamicTick -= OnDynamicTick;
            _window.Dispose();
            _window = null;
        }
    }
}
