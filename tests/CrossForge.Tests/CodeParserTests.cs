using CrossForge.CodeParser;
using CrossForge.Core.Models;
using Xunit;

namespace CrossForge.Tests;

public sealed class CodeParserTests
{
    private readonly ValorantCodeParser _parser = new();
    private readonly ValorantCodeSerializer _serializer = new();

    [Fact]
    public void Parse_DefaultZeroCode_ReturnsOfficialVcrdbDefaults()
    {
        var result = _parser.Parse("0");

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Code);
        Assert.Equal(0, result.Code.Version);
        Assert.False(result.Code.General.AdvancedOptions);
        Assert.True(result.Code.General.CopyPrimaryForAds);
        Assert.Equal(0, result.Code.Primary.ColorId);
        Assert.True(result.Code.Primary.Outlines);
        Assert.Equal(0.5f, result.Code.Primary.OutlineOpacity, 3);
        Assert.Equal(1, result.Code.Primary.OutlineThickness);
        Assert.False(result.Code.Primary.CenterDot);
        Assert.True(result.Code.Primary.InnerLines.Enabled);
        Assert.Equal(6, result.Code.Primary.InnerLines.HorizontalLength);
        Assert.Equal(2, result.Code.Primary.InnerLines.Thickness);
        Assert.Equal(3, result.Code.Primary.InnerLines.Offset);
        Assert.Equal(7, result.Code.Sniper.ColorId);
        Assert.True(result.Code.Sniper.CenterDot);
        Assert.Equal(0.75f, result.Code.Sniper.CenterDotOpacity, 3);
        Assert.Equal("0", _serializer.Serialize(result.Code));
    }

    [Theory]
    [InlineData("Small Dot", "0;P;d;1;f;0;0t;4;0l;1;0o;0;0a;1;0f;0;1b;0")]
    [InlineData("TenZ", "0;s;1;P;c;5;h;0;m;1;0l;4;0o;2;0a;1;0f;0;1b;0;S;c;4;o;1")]
    [InlineData("yay", "0;P;h;0;f;0;0l;4;0o;0;0a;1;0f;0;1b;0")]
    [InlineData("Florescent", "0;s;1;P;c;8;h;0;b;1;f;0;0l;2;0o;1;0a;1;0f;0;1b;0")]
    [InlineData("Demon1", "0;s;1;P;c;5;h;0;f;0;0l;3;0o;1;0a;1;0f;0;1b;0;S;c;1;o;1")]
    [InlineData("LESS", "0;P;o;0;f;0;0t;1;0l;2;0o;0;0a;1;0f;0;1b;0")]
    [InlineData("Aspas", "0;P;c;5;o;1;d;1;z;3;f;0;0b;0;1b;0")]
    [InlineData("GOOGLY EYE", "0;c;1;s;1;P;t;4;o;1;d;1;z;5;a;0.556;0t;10;0l;20;0v;0;0g;1;0o;13;0a;1;0f;0;1t;1;1l;1;1v;0;1g;1;1o;14;1a;1;1s;0.064;1e;0.375;S;c;3;s;0.628;o;1")]
    public void Parse_RealVcrdbSamples_ParsesWithoutErrorsAndRoundTrips(string name, string code)
    {
        var result = _parser.Parse(code);

        Assert.True(result.IsSuccess, $"{name} failed: {result.CombinedErrorMessage}");
        Assert.NotNull(result.Code);
        Assert.Empty(result.Errors);

        var serialized = _serializer.Serialize(result.Code);
        var reparsed = _parser.Parse(serialized);
        Assert.True(reparsed.IsSuccess, $"{name} round-trip failed: {serialized}");
    }

    [Fact]
    public void Parse_FlorescentAndGooglyEye_VerifyExactDecodedProperties()
    {
        var florescent = _parser.Parse("0;s;1;P;c;8;h;0;b;1;f;0;0l;2;0o;1;0a;1;0f;0;1b;0").Code!;
        Assert.True(florescent.General.AdvancedOptions);
        Assert.Equal(8, florescent.Primary.ColorId);
        Assert.True(florescent.Primary.UseCustomColor);
        Assert.Equal("#FFFFFF", ValorantPresetColors.ResolveHexRgb(florescent.Primary.ColorId, florescent.Primary.UseCustomColor, florescent.Primary.CustomColorHex));
        Assert.False(florescent.Primary.Outlines);
        Assert.Equal(2, florescent.Primary.InnerLines.HorizontalLength);
        Assert.Equal(1, florescent.Primary.InnerLines.Offset);
        Assert.False(florescent.Primary.OuterLines.Enabled);

        var googly = _parser.Parse("0;c;1;s;1;P;t;4;o;1;d;1;z;5;a;0.556;0t;10;0l;20;0v;0;0g;1;0o;13;0a;1;0f;0;1t;1;1l;1;1v;0;1g;1;1o;14;1a;1;1s;0.064;1e;0.375;S;c;3;s;0.628;o;1").Code!;
        Assert.True(googly.General.OverrideAllPrimary);
        Assert.True(googly.Primary.InnerLines.IndependentLengths);
        Assert.Equal(20, googly.Primary.InnerLines.HorizontalLength);
        Assert.Equal(0, googly.Primary.InnerLines.VerticalLength);
        Assert.Equal(1, googly.Primary.OuterLines.HorizontalLength);
        Assert.Equal(0, googly.Primary.OuterLines.VerticalLength);
        Assert.Equal(3, googly.Sniper.ColorId);
        Assert.Equal(0.628f, googly.Sniper.CenterDotThickness, 3);
        Assert.Equal(1.0f, googly.Sniper.CenterDotOpacity, 3);
    }

    [Fact]
    public void Parse_AdsAndSniperCustomColors_RespectSectionSpecificRules()
    {
        var code = "0;s;1;p;0;P;c;8;b;1;u;123456FF;A;c;5;d;1;0b;0;1b;0;S;c;8;b;1;t;AABBCC80;s;2.5;o;0.9";
        var parsed = _parser.Parse(code);

        Assert.True(parsed.IsSuccess, parsed.CombinedErrorMessage);
        var model = parsed.Code!;
        Assert.False(model.General.CopyPrimaryForAds);
        Assert.True(model.HasAdsSection);
        Assert.True(model.HasSniperSection);
        Assert.Equal("#123456", ValorantPresetColors.ResolveHexRgb(model.Primary.ColorId, model.Primary.UseCustomColor, model.Primary.CustomColorHex));
        Assert.Equal(5, model.Ads.ColorId);
        Assert.True(model.Ads.CenterDot);
        Assert.False(model.Ads.InnerLines.Enabled);
        Assert.Equal("#AABBCC", ValorantPresetColors.ResolveHexRgb(model.Sniper.ColorId, model.Sniper.UseCustomColor, model.Sniper.CustomColorHex));
        Assert.Equal(128 / 255f, ValorantPresetColors.ResolveCustomColorAlpha(model.Sniper.ColorId, model.Sniper.UseCustomColor, model.Sniper.CustomColorHex), 2);
        Assert.Equal(2.5f, model.Sniper.CenterDotThickness, 3);

        var sections = model.GetAvailableSections();
        Assert.Contains(ValorantSectionKind.Primary, sections);
        Assert.Contains(ValorantSectionKind.Ads, sections);
        Assert.Contains(ValorantSectionKind.Sniper, sections);
    }

    [Fact]
    public void Parse_UnknownParameters_PreservedAndReSerializedWithoutLoss()
    {
        var raw = "0;P;c;5;xz;42;Z;foo;bar";
        var result = _parser.Parse(raw);

        Assert.True(result.IsSuccess);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal("42", result.Code!.UnknownParameters["P"]["xz"]);
        Assert.Equal("bar", result.Code.UnknownParameters["Z"]["foo"]);

        var serialized = _serializer.Serialize(result.Code);
        Assert.Contains("xz;42", serialized);
        Assert.Contains("Z;foo;bar", serialized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1;P;c;5")]
    [InlineData("abc;P;c;5")]
    [InlineData("0;;P;c;5")]
    [InlineData("0;P;c;5;")]
    [InlineData("0;P;0l")]
    [InlineData("0;P;0l;notanint")]
    [InlineData("0;P;u;ZZZZZZ")]
    [InlineData("0;P;h;2")]
    public void Parse_InvalidCodes_ReturnsValidationErrors(string badCode)
    {
        var result = _parser.Parse(badCode);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Extract_HandlesBuilderUrlsDetailUrlsAndNoisyText()
    {
        var builder = ValorantCodeExtractor.Extract("https://www.vcrdb.net/builder?c=0%3BP%3Bc%3B5%3B0l%3B4");
        Assert.Equal(ExtractedInputKind.VcrdbBuilderUrl, builder.Kind);
        Assert.Equal("0;P;c;5;0l;4", builder.ShareCode);

        var detail = ValorantCodeExtractor.Extract("https://www.vcrdb.net/crosshair/67");
        Assert.Equal(ExtractedInputKind.VcrdbCrosshairPageUrl, detail.Kind);
        Assert.Equal("67", detail.CrosshairId);

        var noisy = ValorantCodeExtractor.Extract("Try TenZ crosshair -> 0;s;1;P;c;5;h;0;m;1;0l;4;0o;2;0a;1;0f;0;1b;0 (from VCRDB)");
        Assert.Equal(ExtractedInputKind.ShareCode, noisy.Kind);
        Assert.Equal("0;s;1;P;c;5;h;0;m;1;0l;4;0o;2;0a;1;0f;0;1b;0", noisy.ShareCode);
    }
}
