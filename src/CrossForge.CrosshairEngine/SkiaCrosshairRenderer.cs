using System.Collections.Concurrent;
using System.Globalization;
using CrossForge.Core.Models;
using SkiaSharp;

namespace CrossForge.CrosshairEngine;

/// <summary>
/// High-precision SkiaSharp crosshair renderer producing premultiplied BGRA8888 bitmaps for live UI preview and Win32 UpdateLayeredWindow.
/// </summary>
public sealed class SkiaCrosshairRenderer : IDisposable
{
    private readonly ConcurrentDictionary<string, SKImage?> _imageCache = new(StringComparer.OrdinalIgnoreCase);

    public int CalculateRequiredOverlaySize(CrosshairModel model, float dpiScale = 1.0f, float dynamicSpreadPixels = 0f)
    {
        var scale = Math.Clamp(model.Scale, 0.25f, 5.0f) * Math.Clamp(dpiScale, 1.0f, 4.0f);
        var outlinePad = model.Outline.Enabled ? model.Outline.Thickness * scale : 0f;
        float maxRadius = 12f;

        if (model.ShapeMode == CrosshairShapeMode.CustomImage)
        {
            maxRadius = Math.Max(maxRadius, (model.CustomImage.BaseSize * 0.5f * scale) + outlinePad);
        }
        else if (model.ShapeMode != CrosshairShapeMode.LinesAndDot)
        {
            maxRadius = Math.Max(maxRadius, ((model.ShapeGeometry.Radius + model.ShapeGeometry.Thickness + model.ShapeGeometry.Gap) * scale) + outlinePad);
        }

        if (model.CenterDot.Enabled)
        {
            maxRadius = Math.Max(maxRadius, (model.CenterDot.Thickness * 0.5f * scale) + outlinePad);
        }

        if (model.InnerLines.Enabled)
        {
            var len = Math.Max(model.InnerLines.HorizontalLength, model.InnerLines.EffectiveVerticalLength);
            maxRadius = Math.Max(maxRadius, ((model.InnerLines.Offset + len + dynamicSpreadPixels) * scale) + outlinePad);
        }

        if (model.OuterLines.Enabled)
        {
            var len = Math.Max(model.OuterLines.HorizontalLength, model.OuterLines.EffectiveVerticalLength);
            maxRadius = Math.Max(maxRadius, ((model.OuterLines.Offset + len + dynamicSpreadPixels * 1.35f) * scale) + outlinePad);
        }

        if (MathF.Abs(model.RotationDegrees % 360f) > 0.01f)
        {
            maxRadius *= 1.42f;
        }

        var required = (int)MathF.Ceiling((maxRadius + 8f) * 2f);
        if (required % 2 != 0) required++;
        return Math.Clamp(required, 64, 512);
    }

    public SKBitmap RenderToBitmap(
        CrosshairModel model,
        int width,
        int height,
        float zoomOrDpiScale = 1.0f,
        float dynamicSpreadPixels = 0f)
    {
        var info = new SKImageInfo(Math.Max(8, width), Math.Max(8, height), SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        Render(canvas, model, info.Width, info.Height, zoomOrDpiScale, dynamicSpreadPixels);
        canvas.Flush();
        return bitmap;
    }

    public void Render(
        SKCanvas canvas,
        CrosshairModel model,
        float width,
        float height,
        float zoomOrDpiScale = 1.0f,
        float dynamicSpreadPixels = 0f)
    {
        var masterOpacity = Math.Clamp(model.MasterOpacity, 0f, 1f);
        if (masterOpacity <= 0.001f)
        {
            return;
        }

        var scale = Math.Clamp(model.Scale, 0.25f, 6.0f) * Math.Clamp(zoomOrDpiScale, 0.25f, 12.0f);
        var primaryColor = ParseColor(model.ColorHex, SKColors.White);
        var outlineColor = ParseColor(model.Outline.ColorHex, SKColors.Black);
        var centerX = width * 0.5f;
        var centerY = height * 0.5f;
        var hasRotation = MathF.Abs(model.RotationDegrees % 360f) > 0.01f;

        canvas.Save();
        if (hasRotation)
        {
            canvas.RotateDegrees(model.RotationDegrees, centerX, centerY);
        }

        switch (model.ShapeMode)
        {
            case CrosshairShapeMode.CustomImage:
                RenderCustomImage(canvas, model, centerX, centerY, scale, masterOpacity);
                break;

            case CrosshairShapeMode.Circle:
            case CrosshairShapeMode.Square:
            case CrosshairShapeMode.Diamond:
            case CrosshairShapeMode.HollowCross:
                RenderGeometricShape(canvas, model, centerX, centerY, scale, masterOpacity, primaryColor, outlineColor, dynamicSpreadPixels);
                if (model.CenterDot.Enabled)
                {
                    RenderCenterDot(canvas, model, centerX, centerY, scale, masterOpacity, primaryColor, outlineColor, forceAntialias: true);
                }
                break;

            case CrosshairShapeMode.LinesAndDot:
            default:
                if (model.OuterLines.Enabled)
                {
                    RenderLineGroup(canvas, model.OuterLines, model.Outline, centerX, centerY, scale, masterOpacity, primaryColor, outlineColor, dynamicSpreadPixels * 1.35f, hasRotation);
                }

                if (model.InnerLines.Enabled)
                {
                    RenderLineGroup(canvas, model.InnerLines, model.Outline, centerX, centerY, scale, masterOpacity, primaryColor, outlineColor, dynamicSpreadPixels, hasRotation);
                }

                if (model.CenterDot.Enabled)
                {
                    RenderCenterDot(canvas, model, centerX, centerY, scale, masterOpacity, primaryColor, outlineColor, forceAntialias: hasRotation || model.CenterDot.IsCircular);
                }
                break;
        }

        canvas.Restore();
    }

    private static void RenderLineGroup(
        SKCanvas canvas,
        LineGroupSettings line,
        OutlineSettings outline,
        float cx,
        float cy,
        float scale,
        float masterOpacity,
        SKColor primaryColor,
        SKColor outlineColor,
        float spreadPx,
        bool hasRotation)
    {
        var lineOpacity = Math.Clamp(line.Opacity, 0f, 1f) * masterOpacity;
        if (lineOpacity <= 0.001f || line.Thickness <= 0f)
        {
            return;
        }

        var thickPx = MathF.Max(1f, MathF.Round(line.Thickness * scale));
        var hLenPx = line.HorizontalLength > 0f ? MathF.Max(1f, MathF.Round(line.HorizontalLength * scale)) : 0f;
        var vLenPx = line.EffectiveVerticalLength > 0f ? MathF.Max(1f, MathF.Round(line.EffectiveVerticalLength * scale)) : 0f;
        var offsetPx = MathF.Max(0f, MathF.Round((line.Offset + spreadPx) * scale));

        if (hLenPx <= 0f && vLenPx <= 0f)
        {
            return;
        }

        var rects = BuildCrossArmRects(cx, cy, thickPx, hLenPx, vLenPx, offsetPx, snapToPixels: !hasRotation);
        if (rects.Count == 0)
        {
            return;
        }

        using var fillPath = UnionRects(rects);

        if (outline.Enabled && outline.Opacity > 0.001f && outline.Thickness > 0f)
        {
            var outlineThick = MathF.Max(1f, MathF.Round(outline.Thickness * scale));
            var dilatedRects = rects.Select(r => SKRect.Create(
                r.Left - outlineThick,
                r.Top - outlineThick,
                r.Width + outlineThick * 2f,
                r.Height + outlineThick * 2f)).ToList();

            using var outerPath = UnionRects(dilatedRects);
            using var outlineOnlyPath = outerPath.Op(fillPath, SKPathOp.Difference) ?? outerPath;

            using var outlinePaint = new SKPaint
            {
                Color = ApplyAlpha(outlineColor, outline.Opacity * masterOpacity),
                Style = SKPaintStyle.Fill,
                IsAntialias = hasRotation
            };
            canvas.DrawPath(outlineOnlyPath, outlinePaint);
        }

        using var fillPaint = new SKPaint
        {
            Color = ApplyAlpha(primaryColor, lineOpacity),
            Style = SKPaintStyle.Fill,
            IsAntialias = hasRotation
        };
        canvas.DrawPath(fillPath, fillPaint);
    }

    private static List<SKRect> BuildCrossArmRects(
        float cx,
        float cy,
        float thickness,
        float hLen,
        float vLen,
        float offset,
        bool snapToPixels)
    {
        var rects = new List<SKRect>(5);

        if (snapToPixels)
        {
            int t = (int)thickness;
            int icx = (int)MathF.Round(cx);
            int icy = (int)MathF.Round(cy);

            if (t % 2 == 0)
            {
                int half = t / 2;
                int leftEdge = icx - half;
                int topEdge = icy - half;
                int o = (int)offset;

                if (hLen > 0f)
                {
                    rects.Add(SKRect.Create(icx - o - hLen, topEdge, hLen, t));
                    rects.Add(SKRect.Create(icx + o, topEdge, hLen, t));
                }

                if (vLen > 0f)
                {
                    rects.Add(SKRect.Create(leftEdge, icy - o - vLen, t, vLen));
                    rects.Add(SKRect.Create(leftEdge, icy + o, t, vLen));
                }
            }
            else
            {
                int half = t / 2;
                int centerPxX = icx - 1;
                int centerPxY = icy - 1;
                int leftEdge = centerPxX - half;
                int topEdge = centerPxY - half;
                int o = (int)offset;

                if (hLen > 0f)
                {
                    rects.Add(SKRect.Create(centerPxX - o - hLen, topEdge, hLen, t));
                    rects.Add(SKRect.Create(centerPxX + 1 + o, topEdge, hLen, t));
                }

                if (vLen > 0f)
                {
                    rects.Add(SKRect.Create(leftEdge, centerPxY - o - vLen, t, vLen));
                    rects.Add(SKRect.Create(leftEdge, centerPxY + 1 + o, t, vLen));
                }

                if (o == 0 && hLen > 0f && vLen > 0f)
                {
                    rects.Add(SKRect.Create(leftEdge, topEdge, t, t));
                }
            }
        }
        else
        {
            var halfT = thickness * 0.5f;
            if (hLen > 0f)
            {
                rects.Add(SKRect.Create(cx - offset - hLen, cy - halfT, hLen, thickness));
                rects.Add(SKRect.Create(cx + offset, cy - halfT, hLen, thickness));
            }

            if (vLen > 0f)
            {
                rects.Add(SKRect.Create(cx - halfT, cy - offset - vLen, thickness, vLen));
                rects.Add(SKRect.Create(cx - halfT, cy + offset, thickness, vLen));
            }
        }

        return rects;
    }

    private static void RenderCenterDot(
        SKCanvas canvas,
        CrosshairModel model,
        float cx,
        float cy,
        float scale,
        float masterOpacity,
        SKColor primaryColor,
        SKColor outlineColor,
        bool forceAntialias)
    {
        var dotAlpha = Math.Clamp(model.CenterDot.Opacity, 0f, 1f) * masterOpacity;
        if (dotAlpha <= 0.001f || model.CenterDot.Thickness <= 0f)
        {
            return;
        }

        var size = MathF.Max(1f, MathF.Round(model.CenterDot.Thickness * scale));
        var outlineThick = model.Outline.Enabled && model.Outline.Thickness > 0f && model.Outline.Opacity > 0.001f
            ? MathF.Max(1f, MathF.Round(model.Outline.Thickness * scale))
            : 0f;

        if (model.CenterDot.IsCircular)
        {
            var radius = size * 0.5f;
            if (outlineThick > 0f)
            {
                using var outerDot = BuildCirclePath(cx, cy, radius + outlineThick);
                using var innerDot = BuildCirclePath(cx, cy, radius);
                using var ring = outerDot.Op(innerDot, SKPathOp.Difference) ?? outerDot;

                using var outlinePaint = new SKPaint
                {
                    Color = ApplyAlpha(outlineColor, model.Outline.Opacity * masterOpacity),
                    Style = SKPaintStyle.Fill,
                    IsAntialias = true
                };
                canvas.DrawPath(ring, outlinePaint);
            }

            using var dotPaint = new SKPaint
            {
                Color = ApplyAlpha(primaryColor, dotAlpha),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            canvas.DrawCircle(cx, cy, radius, dotPaint);
            return;
        }

        int d = (int)size;
        int left;
        int top;
        if (d % 2 == 0)
        {
            left = (int)MathF.Round(cx) - (d / 2);
            top = (int)MathF.Round(cy) - (d / 2);
        }
        else
        {
            int centerPxX = (int)MathF.Round(cx) - 1;
            int centerPxY = (int)MathF.Round(cy) - 1;
            left = centerPxX - (d / 2);
            top = centerPxY - (d / 2);
        }

        var dotRect = SKRect.Create(left, top, d, d);

        if (outlineThick > 0f)
        {
            var outerRect = SKRect.Create(
                dotRect.Left - outlineThick,
                dotRect.Top - outlineThick,
                dotRect.Width + outlineThick * 2f,
                dotRect.Height + outlineThick * 2f);

            using var outerPath = BuildRectPath(outerRect);
            using var innerPath = BuildRectPath(dotRect);
            using var outlineRing = outerPath.Op(innerPath, SKPathOp.Difference) ?? outerPath;

            using var outlinePaint = new SKPaint
            {
                Color = ApplyAlpha(outlineColor, model.Outline.Opacity * masterOpacity),
                Style = SKPaintStyle.Fill,
                IsAntialias = forceAntialias
            };
            canvas.DrawPath(outlineRing, outlinePaint);
        }

        using var paint = new SKPaint
        {
            Color = ApplyAlpha(primaryColor, dotAlpha),
            Style = SKPaintStyle.Fill,
            IsAntialias = forceAntialias
        };
        canvas.DrawRect(dotRect, paint);
    }

    private static void RenderGeometricShape(
        SKCanvas canvas,
        CrosshairModel model,
        float cx,
        float cy,
        float scale,
        float masterOpacity,
        SKColor primaryColor,
        SKColor outlineColor,
        float spreadPx)
    {
        var geom = model.ShapeGeometry;
        var radius = MathF.Max(2f, (geom.Radius + spreadPx) * scale);
        var strokeWidth = MathF.Max(1f, geom.Thickness * scale);
        var outlineWidth = model.Outline.Enabled && model.Outline.Opacity > 0.001f && model.Outline.Thickness > 0f
            ? MathF.Max(1f, model.Outline.Thickness * scale)
            : 0f;

        using var shapePath = BuildShapePath(model.ShapeMode, geom, cx, cy, radius, scale, spreadPx);

        if (geom.Filled && model.ShapeMode != CrosshairShapeMode.HollowCross)
        {
            if (outlineWidth > 0f)
            {
                using var strokeOutline = new SKPaint
                {
                    Color = ApplyAlpha(outlineColor, model.Outline.Opacity * masterOpacity),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = outlineWidth * 2f,
                    IsAntialias = true,
                    StrokeJoin = SKStrokeJoin.Miter
                };
                canvas.DrawPath(shapePath, strokeOutline);
            }

            using var fillPaint = new SKPaint
            {
                Color = ApplyAlpha(primaryColor, masterOpacity),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            canvas.DrawPath(shapePath, fillPaint);
        }
        else
        {
            if (outlineWidth > 0f)
            {
                using var outerPaint = new SKPaint
                {
                    Color = ApplyAlpha(outlineColor, model.Outline.Opacity * masterOpacity),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = strokeWidth + outlineWidth * 2f,
                    IsAntialias = model.ShapeMode is CrosshairShapeMode.Circle or CrosshairShapeMode.Diamond,
                    StrokeJoin = SKStrokeJoin.Miter
                };
                canvas.DrawPath(shapePath, outerPaint);
            }

            using var strokePaint = new SKPaint
            {
                Color = ApplyAlpha(primaryColor, masterOpacity),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = strokeWidth,
                IsAntialias = model.ShapeMode is CrosshairShapeMode.Circle or CrosshairShapeMode.Diamond,
                StrokeJoin = SKStrokeJoin.Miter
            };
            canvas.DrawPath(shapePath, strokePaint);
        }
    }

    private static SKPath BuildShapePath(
        CrosshairShapeMode shapeMode,
        ShapeGeometrySettings geom,
        float cx,
        float cy,
        float radius,
        float scale,
        float spreadPx)
    {
        var builder = new SKPathBuilder();
        switch (shapeMode)
        {
            case CrosshairShapeMode.Circle:
                builder.AddCircle(cx, cy, radius);
                return builder.Detach();

            case CrosshairShapeMode.Square:
            {
                var rect = SKRect.Create(cx - radius, cy - radius, radius * 2f, radius * 2f);
                if (geom.CornerRadius > 0.1f)
                {
                    var cr = geom.CornerRadius * scale;
                    builder.AddRoundRect(rect, cr, cr);
                }
                else
                {
                    builder.AddRect(rect);
                }
                return builder.Detach();
            }

            case CrosshairShapeMode.Diamond:
                builder.MoveTo(cx, cy - radius);
                builder.LineTo(cx + radius, cy);
                builder.LineTo(cx, cy + radius);
                builder.LineTo(cx - radius, cy);
                builder.Close();
                return builder.Detach();

            case CrosshairShapeMode.HollowCross:
            {
                var gap = MathF.Max(1f, (geom.Gap + spreadPx) * scale);
                var outer = radius;
                var armHalf = MathF.Max(2f, (geom.Thickness * 1.8f) * scale);
                builder.MoveTo(cx - armHalf, cy - outer);
                builder.LineTo(cx + armHalf, cy - outer);
                builder.LineTo(cx + armHalf, cy - armHalf);
                builder.LineTo(cx + outer, cy - armHalf);
                builder.LineTo(cx + outer, cy + armHalf);
                builder.LineTo(cx + armHalf, cy + armHalf);
                builder.LineTo(cx + armHalf, cy + outer);
                builder.LineTo(cx - armHalf, cy + outer);
                builder.LineTo(cx - armHalf, cy + armHalf);
                builder.LineTo(cx - outer, cy + armHalf);
                builder.LineTo(cx - outer, cy - armHalf);
                builder.LineTo(cx - armHalf, cy - armHalf);
                builder.Close();

                using var crossPath = builder.Detach();
                using var hollowHole = BuildRectPath(SKRect.Create(cx - gap, cy - gap, gap * 2f, gap * 2f));
                return crossPath.Op(hollowHole, SKPathOp.Difference) ?? new SKPath(crossPath);
            }

            default:
                return builder.Detach();
        }
    }

    private void RenderCustomImage(
        SKCanvas canvas,
        CrosshairModel model,
        float cx,
        float cy,
        float scale,
        float masterOpacity)
    {
        var path = model.CustomImage.ImagePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            using var fallbackPaint = new SKPaint
            {
                Color = ApplyAlpha(SKColors.White, masterOpacity * 0.7f),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f * scale,
                IsAntialias = true
            };
            var r = 8f * scale;
            canvas.DrawCircle(cx, cy, r, fallbackPaint);
            canvas.DrawLine(cx - r * 1.4f, cy, cx + r * 1.4f, cy, fallbackPaint);
            canvas.DrawLine(cx, cy - r * 1.4f, cx, cy + r * 1.4f, fallbackPaint);
            return;
        }

        var image = _imageCache.GetOrAdd(path, static p =>
        {
            try
            {
                using var data = SKData.Create(p);
                return data is not null ? SKImage.FromEncodedData(data) : null;
            }
            catch
            {
                return null;
            }
        });

        if (image is null || image.Width <= 0 || image.Height <= 0)
        {
            return;
        }

        var targetSize = MathF.Max(8f, model.CustomImage.BaseSize * scale);
        var aspect = (float)image.Width / image.Height;
        var drawW = aspect >= 1f ? targetSize : targetSize * aspect;
        var drawH = aspect >= 1f ? targetSize / aspect : targetSize;
        var dest = SKRect.Create(cx - drawW * 0.5f, cy - drawH * 0.5f, drawW, drawH);

        using var paint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, (byte)Math.Clamp((int)MathF.Round(masterOpacity * 255f), 0, 255)),
            IsAntialias = true
        };

        if (model.CustomImage.UseTint)
        {
            var tint = ParseColor(model.CustomImage.TintColorHex, SKColors.White);
            paint.ColorFilter = SKColorFilter.CreateBlendMode(tint, SKBlendMode.SrcIn);
        }

        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        canvas.DrawImage(image, dest, sampling, paint);
    }

    private static SKPath BuildRectPath(SKRect rect)
    {
        var builder = new SKPathBuilder();
        builder.AddRect(rect);
        return builder.Detach();
    }

    private static SKPath BuildCirclePath(float cx, float cy, float radius)
    {
        var builder = new SKPathBuilder();
        builder.AddCircle(cx, cy, radius);
        return builder.Detach();
    }

    private static SKPath UnionRects(List<SKRect> rects)
    {
        SKPath? current = null;
        foreach (var rect in rects)
        {
            using var part = BuildRectPath(rect);
            if (current is null)
            {
                current = new SKPath(part);
            }
            else
            {
                var combined = current.Op(part, SKPathOp.Union);
                if (combined is not null)
                {
                    current.Dispose();
                    current = combined;
                }
            }
        }

        return current ?? new SKPath();
    }

    public static SKColor ParseColor(string? hex, SKColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        var span = hex.AsSpan().Trim().TrimStart('#');
        if (span.Length == 6 &&
            byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return new SKColor(r, g, b, 255);
        }

        if (span.Length == 8 &&
            byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a) &&
            byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
            byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
            byte.TryParse(span[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
        {
            return new SKColor(r, g, b, a);
        }

        return fallback;
    }

    private static SKColor ApplyAlpha(SKColor baseColor, float opacity)
    {
        var effectiveAlpha = (byte)Math.Clamp((int)MathF.Round((baseColor.Alpha / 255f) * Math.Clamp(opacity, 0f, 1f) * 255f), 0, 255);
        return new SKColor(baseColor.Red, baseColor.Green, baseColor.Blue, effectiveAlpha);
    }

    public void InvalidateImageCache(string? path = null)
    {
        if (path is null)
        {
            foreach (var img in _imageCache.Values)
            {
                img?.Dispose();
            }
            _imageCache.Clear();
            return;
        }

        if (_imageCache.TryRemove(path, out var removed))
        {
            removed?.Dispose();
        }
    }

    public void Dispose() => InvalidateImageCache();
}
