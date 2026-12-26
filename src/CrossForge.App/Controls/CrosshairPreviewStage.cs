using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using SkiaSharp;

namespace CrossForge.App.Controls;

/// <summary>
/// Hardware-crisp SkiaSharp preview control supporting background presets, zoom, pixel grid, and Before/After comparison.
/// </summary>
public sealed class CrosshairPreviewStage : UserControl
{
    private static readonly SkiaCrosshairRenderer SharedRenderer = new();

    public static readonly DependencyProperty CrosshairModelProperty =
        DependencyProperty.Register(nameof(CrosshairModel), typeof(CrosshairModel), typeof(CrosshairPreviewStage),
            new PropertyMetadata(null, OnVisualStateChanged));

    public static readonly DependencyProperty CompareBaselineModelProperty =
        DependencyProperty.Register(nameof(CompareBaselineModel), typeof(CrosshairModel), typeof(CrosshairPreviewStage),
            new PropertyMetadata(null, OnVisualStateChanged));

    public static readonly DependencyProperty ShowComparisonProperty =
        DependencyProperty.Register(nameof(ShowComparison), typeof(bool), typeof(CrosshairPreviewStage),
            new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty BackgroundPresetProperty =
        DependencyProperty.Register(nameof(BackgroundPreset), typeof(PreviewBackgroundPreset), typeof(CrosshairPreviewStage),
            new PropertyMetadata(PreviewBackgroundPreset.Dark, OnVisualStateChanged));

    public static readonly DependencyProperty ZoomProperty =
        DependencyProperty.Register(nameof(Zoom), typeof(double), typeof(CrosshairPreviewStage),
            new PropertyMetadata(1.0, OnVisualStateChanged));

    public static readonly DependencyProperty ShowPixelGridProperty =
        DependencyProperty.Register(nameof(ShowPixelGrid), typeof(bool), typeof(CrosshairPreviewStage),
            new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty DynamicSpreadPixelsProperty =
        DependencyProperty.Register(nameof(DynamicSpreadPixels), typeof(double), typeof(CrosshairPreviewStage),
            new PropertyMetadata(0.0, OnVisualStateChanged));

    public CrosshairModel? CrosshairModel
    {
        get => (CrosshairModel?)GetValue(CrosshairModelProperty);
        set => SetValue(CrosshairModelProperty, value);
    }

    public CrosshairModel? CompareBaselineModel
    {
        get => (CrosshairModel?)GetValue(CompareBaselineModelProperty);
        set => SetValue(CompareBaselineModelProperty, value);
    }

    public bool ShowComparison
    {
        get => (bool)GetValue(ShowComparisonProperty);
        set => SetValue(ShowComparisonProperty, value);
    }

    public PreviewBackgroundPreset BackgroundPreset
    {
        get => (PreviewBackgroundPreset)GetValue(BackgroundPresetProperty);
        set => SetValue(BackgroundPresetProperty, value);
    }

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public bool ShowPixelGrid
    {
        get => (bool)GetValue(ShowPixelGridProperty);
        set => SetValue(ShowPixelGridProperty, value);
    }

    public double DynamicSpreadPixels
    {
        get => (double)GetValue(DynamicSpreadPixelsProperty);
        set => SetValue(DynamicSpreadPixelsProperty, value);
    }

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private WriteableBitmap? _writeableBitmap;
    private bool _isDirty = true;

    public CrosshairPreviewStage()
    {
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        Content = _image;
        SizeChanged += (_, _) =>
        {
            _isDirty = true;
            if (IsLoaded && IsVisible) Redraw();
        };
        Loaded += (_, _) =>
        {
            if (_isDirty && IsVisible) Redraw();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && IsLoaded && _isDirty) Redraw();
        };
        Unloaded += (_, _) => ReleaseBuffers();
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CrosshairPreviewStage stage)
        {
            stage._isDirty = true;
            if (stage.IsLoaded && stage.IsVisible)
            {
                stage.Redraw();
            }
        }
    }

    public void ReleaseBuffers()
    {
        _image.Source = null;
        _writeableBitmap = null;
        _isDirty = true;
    }

    public void Redraw()
    {
        if (!IsLoaded || !IsVisible)
        {
            _isDirty = true;
            return;
        }

        int w = Math.Max(64, (int)Math.Round(ActualWidth > 10 ? ActualWidth : Width > 10 ? Width : 240));
        int h = Math.Max(64, (int)Math.Round(ActualHeight > 10 ? ActualHeight : Height > 10 ? Height : 180));

        var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        using var canvas = new SKCanvas(bmp);

        DrawBackground(canvas, w, h, BackgroundPreset, ShowPixelGrid, (float)Zoom);

        if (ShowComparison && CompareBaselineModel is not null && CrosshairModel is not null)
        {
            float halfW = w * 0.5f;

            canvas.Save();
            canvas.ClipRect(SKRect.Create(0, 0, halfW, h));
            canvas.Translate(-(w * 0.25f), 0);
            RenderCrispCrosshairToCanvas(canvas, CompareBaselineModel, w, h, (float)Zoom, 0f);
            canvas.Restore();

            canvas.Save();
            canvas.ClipRect(SKRect.Create(halfW, 0, halfW, h));
            canvas.Translate(w * 0.25f, 0);
            RenderCrispCrosshairToCanvas(canvas, CrosshairModel, w, h, (float)Zoom, (float)DynamicSpreadPixels);
            canvas.Restore();

            using var dividerPaint = new SKPaint { Color = new SKColor(255, 255, 255, 90), StrokeWidth = 1 };
            canvas.DrawLine(halfW, 0, halfW, h, dividerPaint);

            using var badgeFont = new SKFont(SKTypeface.Default, 11);
            using var labelPaint = new SKPaint { Color = new SKColor(220, 224, 232, 210), IsAntialias = true };
            canvas.DrawText("Before", 10, 18, SKTextAlign.Left, badgeFont, labelPaint);
            canvas.DrawText("After", halfW + 10, 18, SKTextAlign.Left, badgeFont, labelPaint);
        }
        else if (CrosshairModel is not null)
        {
            RenderCrispCrosshairToCanvas(canvas, CrosshairModel, w, h, (float)Zoom, (float)DynamicSpreadPixels);
        }

        canvas.Flush();

        if (_writeableBitmap is null || _writeableBitmap.PixelWidth != w || _writeableBitmap.PixelHeight != h)
        {
            _writeableBitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
            _image.Source = _writeableBitmap;
        }

        _writeableBitmap.WritePixels(new Int32Rect(0, 0, w, h), bmp.GetPixels(), bmp.ByteCount, bmp.RowBytes);
        _isDirty = false;
    }

    private static void RenderCrispCrosshairToCanvas(
        SKCanvas targetCanvas,
        CrosshairModel model,
        int targetW,
        int targetH,
        float zoom,
        float dynamicSpreadPx)
    {
        bool useVectorZoom = model.ShapeMode == CrosshairShapeMode.CustomImage ||
                             MathF.Abs(model.RotationDegrees % 360f) > 0.01f ||
                             model.ShapeMode is CrosshairShapeMode.Circle or CrosshairShapeMode.Diamond;

        if (useVectorZoom)
        {
            SharedRenderer.Render(targetCanvas, model, targetW, targetH, zoom, dynamicSpreadPx);
            return;
        }

        int baseSize = Math.Clamp(
            SharedRenderer.CalculateRequiredOverlaySize(model, dpiScale: 1.0f, dynamicSpreadPixels: dynamicSpreadPx),
            64,
            256);

        using var baseBmp = SharedRenderer.RenderToBitmap(model, baseSize, baseSize, zoomOrDpiScale: 1.0f, dynamicSpreadPixels: dynamicSpreadPx);
        using var baseImg = SKImage.FromBitmap(baseBmp);

        float clampedZoom = Math.Clamp(zoom, 0.5f, 12f);
        float scaledW = MathF.Round(baseSize * clampedZoom);
        float scaledH = MathF.Round(baseSize * clampedZoom);
        int left = (int)MathF.Round((targetW - scaledW) * 0.5f);
        int top = (int)MathF.Round((targetH - scaledH) * 0.5f);
        var dest = SKRect.Create(left, top, scaledW, scaledH);

        var nearest = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        targetCanvas.DrawImage(baseImg, dest, nearest);
    }

    private static void DrawBackground(
        SKCanvas canvas,
        int w,
        int h,
        PreviewBackgroundPreset preset,
        bool showPixelGrid,
        float zoom)
    {
        switch (preset)
        {
            case PreviewBackgroundPreset.CheckerGrid:
            {
                canvas.Clear(new SKColor(24, 28, 34));
                using var altPaint = new SKPaint { Color = new SKColor(33, 38, 46) };
                const int cell = 14;
                for (int y = 0; y < h; y += cell)
                {
                    for (int x = 0; x < w; x += cell)
                    {
                        if (((x / cell) + (y / cell)) % 2 == 0)
                        {
                            canvas.DrawRect(x, y, cell, cell, altPaint);
                        }
                    }
                }
                break;
            }
            case PreviewBackgroundPreset.Midtone:
                canvas.Clear(new SKColor(115, 122, 134));
                break;
            case PreviewBackgroundPreset.Light:
                canvas.Clear(new SKColor(232, 236, 242));
                break;
            case PreviewBackgroundPreset.DustArena:
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(0, h),
                    [new SKColor(148, 124, 92), new SKColor(196, 170, 132)],
                    SKShaderTileMode.Clamp);
                using var p = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, w, h, p);
                break;
            }
            case PreviewBackgroundPreset.NightSky:
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(0, h),
                    [new SKColor(16, 28, 48), new SKColor(34, 52, 78)],
                    SKShaderTileMode.Clamp);
                using var p = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, w, h, p);
                break;
            }
            case PreviewBackgroundPreset.StoneWall:
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(w, h),
                    [new SKColor(125, 120, 110), new SKColor(105, 100, 91)],
                    SKShaderTileMode.Clamp);
                using var p = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, w, h, p);
                using var linePaint = new SKPaint { Color = new SKColor(82, 78, 70, 70), StrokeWidth = 1 };
                for (int y = h / 3; y < h; y += h / 3) canvas.DrawLine(0, y, w, y, linePaint);
                break;
            }
            case PreviewBackgroundPreset.GreenBox:
            {
                canvas.Clear(new SKColor(140, 224, 122));
                using var trimPaint = new SKPaint { Color = new SKColor(102, 166, 90, 90), StrokeWidth = 1.5f };
                canvas.DrawLine(0, 0, w, h, trimPaint);
                canvas.DrawLine(w, 0, 0, h, trimPaint);
                using var gridPaint = new SKPaint { Color = new SKColor(88, 152, 78, 65), StrokeWidth = 1 };
                for (int i = 20; i < w; i += 24) canvas.DrawLine(i, 0, i, h, gridPaint);
                for (int j = 20; j < h; j += 24) canvas.DrawLine(0, j, w, j, gridPaint);
                break;
            }
            case PreviewBackgroundPreset.WarmWall:
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(0, h),
                    [new SKColor(168, 121, 83), new SKColor(143, 96, 61)],
                    SKShaderTileMode.Clamp);
                using var p = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, w, h, p);
                break;
            }
            case PreviewBackgroundPreset.BlueWall:
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(0, h),
                    [new SKColor(93, 127, 163), new SKColor(68, 97, 130)],
                    SKShaderTileMode.Clamp);
                using var p = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, w, h, p);
                break;
            }
            case PreviewBackgroundPreset.BrightSky:
            {
                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(0, h),
                    [new SKColor(200, 214, 229), new SKColor(157, 181, 206)],
                    SKShaderTileMode.Clamp);
                using var p = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, w, h, p);
                break;
            }
            case PreviewBackgroundPreset.Dark:
            default:
                canvas.Clear(new SKColor(14, 16, 19));
                break;
        }

        if (showPixelGrid)
        {
            int step = zoom >= 2f ? Math.Max(2, (int)MathF.Round(zoom)) : Math.Max(4, (int)MathF.Round(4f * MathF.Max(1f, zoom * 0.5f)));
            using var gridPaint = new SKPaint { Color = new SKColor(255, 255, 255, 22), StrokeWidth = 1 };
            for (int x = w / 2; x < w; x += step) canvas.DrawLine(x, 0, x, h, gridPaint);
            for (int x = w / 2 - step; x >= 0; x -= step) canvas.DrawLine(x, 0, x, h, gridPaint);
            for (int y = h / 2; y < h; y += step) canvas.DrawLine(0, y, w, y, gridPaint);
            for (int y = h / 2 - step; y >= 0; y -= step) canvas.DrawLine(0, y, w, y, gridPaint);

            using var axisPaint = new SKPaint { Color = new SKColor(255, 255, 255, 44), StrokeWidth = 1 };
            canvas.DrawLine(w / 2f, 0, w / 2f, h, axisPaint);
            canvas.DrawLine(0, h / 2f, w, h / 2f, axisPaint);
        }
    }
}
