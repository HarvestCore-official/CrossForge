using System.IO;
using System.Windows.Media.Imaging;
using SkiaSharp;
using Xunit;

namespace CrossForge.Tests;

public sealed class IconAssetTests
{
    private static string AssetsDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "CrossForge.App", "Assets"));

    [Fact]
    public void CrossForgePng_ExistsAndHas512Dimensions()
    {
        var pngPath = Path.Combine(AssetsDir, "CrossForge.png");
        Assert.True(File.Exists(pngPath), $"Missing {pngPath}");

        using var bmp = SKBitmap.Decode(pngPath);
        Assert.NotNull(bmp);
        Assert.Equal(512, bmp.Width);
        Assert.Equal(512, bmp.Height);
    }

    [Fact]
    public void CrossForgeIco_ContainsAllEightRequiredSizesAndDecodesInWpf()
    {
        var icoPath = Path.Combine(AssetsDir, "CrossForge.ico");
        Assert.True(File.Exists(icoPath), $"Missing {icoPath}");

        var bytes = File.ReadAllBytes(icoPath);
        Assert.True(bytes.Length > 22);
        Assert.Equal(0, BitConverter.ToUInt16(bytes, 0));
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2));

        ushort count = BitConverter.ToUInt16(bytes, 4);
        Assert.Equal(8, count);

        var sizes = new List<int>();
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + i * 16;
            int w = bytes[entry] == 0 ? 256 : bytes[entry];
            int h = bytes[entry + 1] == 0 ? 256 : bytes[entry + 1];
            Assert.Equal(w, h);
            sizes.Add(w);
        }

        int[] expected = [16, 20, 24, 32, 48, 64, 128, 256];
        Assert.Equal(expected, sizes);

        using var fs = File.OpenRead(icoPath);
        var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Assert.Equal(8, decoder.Frames.Count);
    }
}
