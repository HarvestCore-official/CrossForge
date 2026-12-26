using CrossForge.CodeParser;
using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using SkiaSharp;
using Xunit;

namespace CrossForge.Tests;

public sealed class CrosshairEngineTests
{
    private readonly ValorantCodeParser _parser = new();
    private readonly ValorantToCrossForgeConverter _converter = new();
    private readonly SkiaCrosshairRenderer _renderer = new();

    [Fact]
    public void Convert_TenZWithDynamics_ReportsSupportedAndPartialTruthfully()
    {
        var code = _parser.Parse("0;s;1;P;c;5;h;0;m;1;0l;4;0o;2;0a;1;0f;0;1b;0;S;c;4;o;1").Code!;
        var output = _converter.Convert(code, ValorantSectionKind.Primary);

        Assert.Equal("#00FFFF", output.Model.ColorHex);
        Assert.False(output.Model.Outline.Enabled);
        Assert.True(output.Model.InnerLines.Enabled);
        Assert.Equal(4f, output.Model.InnerLines.HorizontalLength);
        Assert.Equal(2f, output.Model.InnerLines.Offset);
        Assert.False(output.Model.OuterLines.Enabled);

        Assert.NotEmpty(output.Report.SupportedItems);
        Assert.Contains(output.Report.PartiallySupportedItems, i => i.Key.Contains("0m"));
    }

    [Fact]
    public void Convert_SniperSection_ProducesCircularSniperDot()
    {
        var code = _parser.Parse("0;s;1;P;c;5;h;0;0l;4;S;c;8;b;1;t;112233FF;s;2.0;o;0.9").Code!;
        var output = _converter.Convert(code, ValorantSectionKind.Sniper);

        Assert.Equal("#112233", output.Model.ColorHex);
        Assert.True(output.Model.CenterDot.Enabled);
        Assert.True(output.Model.CenterDot.IsCircular);
        Assert.False(output.Model.InnerLines.Enabled);
        Assert.False(output.Model.OuterLines.Enabled);
        Assert.Contains(output.Report.UnsupportedItems, i => i.Key == "scope");
    }

    [Fact]
    public void ReverseConvert_LinesAndDotCrosshair_GeneratesValidValorantCode()
    {
        var model = new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            ColorHex = "#00FFAA",
            MasterOpacity = 1f,
            CenterDot = new CenterDotSettings { Enabled = true, Thickness = 3, Opacity = 0.9f },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1, Opacity = 0.5f },
            InnerLines = new LineGroupSettings { Enabled = true, HorizontalLength = 5, VerticalLength = 5, Thickness = 2, Offset = 2, Opacity = 1f },
            OuterLines = new LineGroupSettings { Enabled = false }
        };

        var exported = _converter.TryConvertToValorantCode(model);
        Assert.NotNull(exported);

        var reparsed = _parser.Parse(exported);
        Assert.True(reparsed.IsSuccess, reparsed.CombinedErrorMessage);
        Assert.True(reparsed.Code!.Primary.CenterDot);
        Assert.Equal(5, reparsed.Code.Primary.InnerLines.HorizontalLength);
    }

    [Fact]
    public void Renderer_TransparentBackgroundAndExactColorPixels_AreCrispAndSymmetric()
    {
        // Classic cyan cross with outline disabled
        var code = _parser.Parse("0;P;c;5;h;0;f;0;0t;2;0l;4;0o;2;0a;1;0f;0;1b;0").Code!;
        var model = _converter.Convert(code).Model;

        using var bmp = _renderer.RenderToBitmap(model, 64, 64);

        // Corner background must be 100% transparent
        var corner = bmp.GetPixel(0, 0);
        Assert.Equal(0, corner.Alpha);

        // Exact center gap (32, 32) and (31, 31) must be transparent because offset=2
        Assert.Equal(0, bmp.GetPixel(31, 31).Alpha);
        Assert.Equal(0, bmp.GetPixel(32, 32).Alpha);

        // Right arm spans x=[34..38), y=[31..33) -> cyan (R=0, G=255, B=255, A=255)
        var rightInner = bmp.GetPixel(34, 31);
        var rightOuterTip = bmp.GetPixel(37, 32);
        var beyondRight = bmp.GetPixel(38, 31);
        Assert.Equal(new SKColor(0, 255, 255, 255), rightInner);
        Assert.Equal(new SKColor(0, 255, 255, 255), rightOuterTip);
        Assert.Equal(0, beyondRight.Alpha);

        // Left arm spans x=[26..30), y=[31..33) symmetrically
        Assert.Equal(new SKColor(0, 255, 255, 255), bmp.GetPixel(29, 31));
        Assert.Equal(new SKColor(0, 255, 255, 255), bmp.GetPixel(26, 32));
        Assert.Equal(0, bmp.GetPixel(25, 31).Alpha);
    }

    [Fact]
    public void Renderer_GooglyEyeIndependentLengths_DrawsOnlyHorizontalInnerArm()
    {
        var code = _parser.Parse("0;c;1;s;1;P;t;4;o;1;d;1;z;5;a;0.556;0t;10;0l;20;0v;0;0g;1;0o;13;0a;1;0f;0;1t;1;1l;1;1v;0;1g;1;1o;14;1a;1;1s;0.064;1e;0.375;S;c;3;s;0.628;o;1").Code!;
        var model = _converter.Convert(code).Model;

        using var bmp = _renderer.RenderToBitmap(model, 128, 128);

        // Far horizontal inner line arm at y=64, x=64 + 13 + 5 = 82 must be rendered
        var horizontalPixel = bmp.GetPixel(82, 64);
        Assert.True(horizontalPixel.Alpha > 200);

        // Far vertical axis (0v=0, 1v=0) at x=64, y=64 + 25 = 89 must stay transparent
        var verticalFarPixel = bmp.GetPixel(64, 89);
        Assert.Equal(0, verticalFarPixel.Alpha);
    }

    [Fact]
    public void Presets_AllNinePresetsAndStarterProfiles_RenderNonEmptyPixels()
    {
        var presets = CrosshairPresets.GetDesignerPresets();
        Assert.Equal(9, presets.Count);

        foreach (var preset in presets)
        {
            var size = _renderer.CalculateRequiredOverlaySize(preset.Model);
            using var bmp = _renderer.RenderToBitmap(preset.Model, size, size);
            var nonTransparent = CountOpaqueOrSemiTransparentPixels(bmp);
            Assert.True(nonTransparent > 0, $"Preset {preset.DisplayName} produced empty bitmap.");
        }

        var starters = CrosshairPresets.CreateStarterProfiles();
        Assert.Equal(12, starters.Count);
    }

    [Fact]
    public void Renderer_MissingCustomImage_FallsBackGracefullyWithoutThrowing()
    {
        var model = new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.CustomImage,
            CustomImage = new CustomImageSettings
            {
                ImagePath = @"C:\nonexistent\crosshair_missing_12345.png",
                BaseSize = 32f
            }
        };

        using var bmp = _renderer.RenderToBitmap(model, 64, 64);
        Assert.True(CountOpaqueOrSemiTransparentPixels(bmp) > 0);
    }

    private static int CountOpaqueOrSemiTransparentPixels(SKBitmap bmp)
    {
        int count = 0;
        for (int y = 0; y < bmp.Height; y++)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                if (bmp.GetPixel(x, y).Alpha > 0)
                {
                    count++;
                }
            }
        }
        return count;
    }
}
