using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace CrossForge.App.Helpers;

public static class SkiaBitmapConverter
{
    public static BitmapSource ToBitmapSource(SKBitmap bitmap)
    {
        var pixelWidth = bitmap.Width;
        var pixelHeight = bitmap.Height;
        var stride = bitmap.RowBytes;
        var bytes = bitmap.GetPixelSpan();
        var buffer = bytes.ToArray();

        var source = BitmapSource.Create(
            pixelWidth,
            pixelHeight,
            96,
            96,
            PixelFormats.Pbgra32,
            null,
            buffer,
            stride);

        source.Freeze();
        return source;
    }
}
