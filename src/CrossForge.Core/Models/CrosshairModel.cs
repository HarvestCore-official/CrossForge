namespace CrossForge.Core.Models;

/// <summary>
/// Structural geometry family rendered by CrossForge.
/// </summary>
public enum CrosshairShapeMode
{
    LinesAndDot = 0,
    Circle = 1,
    Square = 2,
    Diamond = 3,
    HollowCross = 4,
    CustomImage = 5
}

/// <summary>
/// Origin of a saved crosshair profile.
/// </summary>
public enum CrosshairSource
{
    Custom = 0,
    Preset = 1,
    ValorantImport = 2,
    ImageImport = 3
}

/// <summary>
/// VALORANT share code sub-profile section selected during import.
/// </summary>
public enum ValorantSectionKind
{
    Primary = 0,
    Ads = 1,
    Sniper = 2
}

/// <summary>
/// Settings for the center dot reticle element.
/// </summary>
public sealed class CenterDotSettings
{
    public bool Enabled { get; set; }
    public float Opacity { get; set; } = 1.0f;
    public float Thickness { get; set; } = 2.0f;
    public bool IsCircular { get; set; }

    public CenterDotSettings Clone() => new()
    {
        Enabled = Enabled,
        Opacity = Opacity,
        Thickness = Thickness,
        IsCircular = IsCircular
    };
}

/// <summary>
/// Settings for crosshair element outlines.
/// </summary>
public sealed class OutlineSettings
{
    public bool Enabled { get; set; } = true;
    public float Opacity { get; set; } = 0.5f;
    public float Thickness { get; set; } = 1.0f;
    public string ColorHex { get; set; } = "#000000";

    public OutlineSettings Clone() => new()
    {
        Enabled = Enabled,
        Opacity = Opacity,
        Thickness = Thickness,
        ColorHex = ColorHex
    };
}

/// <summary>
/// Settings for inner or outer crosshair line arms.
/// </summary>
public sealed class LineGroupSettings
{
    public bool Enabled { get; set; } = true;
    public float Opacity { get; set; } = 0.8f;
    public float HorizontalLength { get; set; } = 6.0f;
    public float VerticalLength { get; set; } = 6.0f;
    public bool IndependentLengths { get; set; }
    public float Thickness { get; set; } = 2.0f;
    public float Offset { get; set; } = 3.0f;

    public float EffectiveVerticalLength => IndependentLengths ? VerticalLength : HorizontalLength;

    public LineGroupSettings Clone() => new()
    {
        Enabled = Enabled,
        Opacity = Opacity,
        HorizontalLength = HorizontalLength,
        VerticalLength = VerticalLength,
        IndependentLengths = IndependentLengths,
        Thickness = Thickness,
        Offset = Offset
    };
}

/// <summary>
/// Settings for geometric presets (Circle, Square, Diamond, HollowCross).
/// </summary>
public sealed class ShapeGeometrySettings
{
    public float Radius { get; set; } = 8.0f;
    public float Thickness { get; set; } = 2.0f;
    public float Gap { get; set; } = 2.0f;
    public float CornerRadius { get; set; }
    public bool Filled { get; set; }

    public ShapeGeometrySettings Clone() => new()
    {
        Radius = Radius,
        Thickness = Thickness,
        Gap = Gap,
        CornerRadius = CornerRadius,
        Filled = Filled
    };
}

/// <summary>
/// Optional manual dynamic recoil expansion triggered by user input without inspecting game state.
/// </summary>
public sealed class DynamicEffectSettings
{
    public bool ManualDynamicEnabled { get; set; }
    public bool ExpandOnLeftClick { get; set; } = true;
    public float ExpansionPixels { get; set; } = 4.0f;
    public float RecoverySpeed { get; set; } = 18.0f;
    public bool FadeWithExpansion { get; set; }

    public DynamicEffectSettings Clone() => new()
    {
        ManualDynamicEnabled = ManualDynamicEnabled,
        ExpandOnLeftClick = ExpandOnLeftClick,
        ExpansionPixels = ExpansionPixels,
        RecoverySpeed = RecoverySpeed,
        FadeWithExpansion = FadeWithExpansion
    };
}

/// <summary>
/// Settings for bitmap image crosshairs imported from PNG/ICO/WEBP/SVG-rasterized files.
/// </summary>
public sealed class CustomImageSettings
{
    public string ImagePath { get; set; } = string.Empty;
    public bool UseTint { get; set; }
    public string TintColorHex { get; set; } = "#FFFFFF";
    public float BaseSize { get; set; } = 32.0f;

    public CustomImageSettings Clone() => new()
    {
        ImagePath = ImagePath,
        UseTint = UseTint,
        TintColorHex = TintColorHex,
        BaseSize = BaseSize
    };
}

/// <summary>
/// Metadata preserved from a VALORANT share code import to avoid silent data loss.
/// </summary>
public sealed class ValorantImportMetadata
{
    public ValorantSectionKind SelectedSection { get; set; } = ValorantSectionKind.Primary;
    public List<ValorantSectionKind> AvailableSections { get; set; } = [ValorantSectionKind.Primary];
    public bool OverrideAllPrimary { get; set; }
    public Dictionary<string, Dictionary<string, string>> UnknownParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public ValorantImportMetadata Clone()
    {
        var unknownCopy = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, entries) in UnknownParameters)
        {
            unknownCopy[section] = new Dictionary<string, string>(entries, StringComparer.OrdinalIgnoreCase);
        }

        return new ValorantImportMetadata
        {
            SelectedSection = SelectedSection,
            AvailableSections = [.. AvailableSections],
            OverrideAllPrimary = OverrideAllPrimary,
            UnknownParameters = unknownCopy
        };
    }
}

/// <summary>
/// Canonical CrossForge internal crosshair representation used by the Designer, Converter, and SkiaSharp Renderer.
/// </summary>
public sealed class CrosshairModel
{
    public CrosshairShapeMode ShapeMode { get; set; } = CrosshairShapeMode.LinesAndDot;
    public string ColorHex { get; set; } = "#00FF00";
    public float MasterOpacity { get; set; } = 1.0f;
    public float Scale { get; set; } = 1.0f;
    public float RotationDegrees { get; set; }

    public CenterDotSettings CenterDot { get; set; } = new();
    public OutlineSettings Outline { get; set; } = new();
    public LineGroupSettings InnerLines { get; set; } = new();
    public LineGroupSettings OuterLines { get; set; } = new()
    {
        Enabled = false,
        Opacity = 0.35f,
        HorizontalLength = 2.0f,
        VerticalLength = 2.0f,
        Thickness = 2.0f,
        Offset = 10.0f
    };
    public ShapeGeometrySettings ShapeGeometry { get; set; } = new();
    public DynamicEffectSettings DynamicEffects { get; set; } = new();
    public CustomImageSettings CustomImage { get; set; } = new();
    public ValorantImportMetadata? ValorantMetadata { get; set; }

    public CrosshairModel Clone() => new()
    {
        ShapeMode = ShapeMode,
        ColorHex = ColorHex,
        MasterOpacity = MasterOpacity,
        Scale = Scale,
        RotationDegrees = RotationDegrees,
        CenterDot = CenterDot.Clone(),
        Outline = Outline.Clone(),
        InnerLines = InnerLines.Clone(),
        OuterLines = OuterLines.Clone(),
        ShapeGeometry = ShapeGeometry.Clone(),
        DynamicEffects = DynamicEffects.Clone(),
        CustomImage = CustomImage.Clone(),
        ValorantMetadata = ValorantMetadata?.Clone()
    };
}
