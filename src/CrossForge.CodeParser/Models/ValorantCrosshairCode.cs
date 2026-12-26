using CrossForge.Core.Models;

namespace CrossForge.CodeParser.Models;

/// <summary>
/// Section 0 (Profile / General) settings in a VALORANT crosshair share code.
/// </summary>
public sealed class ValorantGeneralSettings
{
    public bool AdvancedOptions { get; set; } // 0:s (default 0)
    public bool CopyPrimaryForAds { get; set; } = true; // 0:p (default 1)
    public bool OverrideAllPrimary { get; set; } // 0:c (default 0)
}

/// <summary>
/// Inner or outer line parameters inside Primary (P) or ADS (A) sections.
/// </summary>
public sealed class ValorantLineSettings
{
    public bool Enabled { get; set; }
    public float Opacity { get; set; }
    public int HorizontalLength { get; set; }
    public int VerticalLength { get; set; }
    public bool IndependentLengths { get; set; }
    public int Thickness { get; set; }
    public int Offset { get; set; }
    public bool MovementError { get; set; }
    public float MovementErrorMultiplier { get; set; } = 1.0f;
    public bool FiringError { get; set; } = true;
    public float FiringErrorMultiplier { get; set; } = 1.0f;

    public int EffectiveVerticalLength => IndependentLengths ? VerticalLength : HorizontalLength;

    public static ValorantLineSettings CreateDefaultInner() => new()
    {
        Enabled = true,
        Opacity = 0.8f,
        HorizontalLength = 6,
        VerticalLength = 6,
        IndependentLengths = false,
        Thickness = 2,
        Offset = 3,
        MovementError = false,
        MovementErrorMultiplier = 1.0f,
        FiringError = true,
        FiringErrorMultiplier = 1.0f
    };

    public static ValorantLineSettings CreateDefaultOuter() => new()
    {
        Enabled = true,
        Opacity = 0.35f,
        HorizontalLength = 2,
        VerticalLength = 2,
        IndependentLengths = false,
        Thickness = 2,
        Offset = 10,
        MovementError = true,
        MovementErrorMultiplier = 1.0f,
        FiringError = true,
        FiringErrorMultiplier = 1.0f
    };
}

/// <summary>
/// Primary (P) or ADS (A) reticle settings with VCRDB-verified defaults.
/// </summary>
public sealed class ValorantReticleSettings
{
    public bool ShowSpectatedPlayer { get; set; } = true; // P:s (default 1)
    public bool FadeWithFiringError { get; set; } = true; // P:f (default 1)

    public int ColorId { get; set; } // c (0-8, default 0 White)
    public bool UseCustomColor { get; set; } // b (default 0)
    public string CustomColorHex { get; set; } = "FFFFFFFF"; // u (default FFFFFFFF)

    public bool Outlines { get; set; } = true; // h (default 1)
    public float OutlineOpacity { get; set; } = 0.5f; // o (default 0.5)
    public int OutlineThickness { get; set; } = 1; // t (1-6, default 1)

    public bool CenterDot { get; set; } // d (default 0)
    public float CenterDotOpacity { get; set; } = 1.0f; // a (default 1)
    public int CenterDotThickness { get; set; } = 2; // z (1-6, default 2)

    public bool OverrideFiringErrorOffset { get; set; } // m (default 0)

    public ValorantLineSettings InnerLines { get; set; } = ValorantLineSettings.CreateDefaultInner();
    public ValorantLineSettings OuterLines { get; set; } = ValorantLineSettings.CreateDefaultOuter();
}

/// <summary>
/// Sniper Scope (S) settings with VCRDB-verified defaults (Red #FF0000, Dot On, hex key 't').
/// </summary>
public sealed class ValorantSniperSettings
{
    public int ColorId { get; set; } = 7; // S:c (default 7 Red)
    public bool UseCustomColor { get; set; } // S:b (default 0)
    public string CustomColorHex { get; set; } = "FF0000FF"; // S:t (default FF0000FF)
    public bool CenterDot { get; set; } = true; // S:d (default 1)
    public float CenterDotOpacity { get; set; } = 0.75f; // S:o (default 0.75)
    public float CenterDotThickness { get; set; } = 1.0f; // S:s (0-4, default 1)
}

/// <summary>
/// Parsed structured representation of a VALORANT crosshair profile share code.
/// </summary>
public sealed class ValorantCrosshairCode
{
    public string RawCode { get; set; } = "0";
    public int Version { get; set; }
    public ValorantGeneralSettings General { get; set; } = new();
    public ValorantReticleSettings Primary { get; set; } = new();
    public ValorantReticleSettings Ads { get; set; } = new();
    public ValorantSniperSettings Sniper { get; set; } = new();

    public bool HasPrimarySection { get; set; }
    public bool HasAdsSection { get; set; }
    public bool HasSniperSection { get; set; }

    /// <summary>
    /// Unknown section/key/value tokens preserved without data loss.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> UnknownParameters { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// All explicitly present key-value tokens grouped by section (`0`, `P`, `A`, `S`, etc.).
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> ExplicitTokensBySection { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ValorantSectionKind> GetAvailableSections()
    {
        var list = new List<ValorantSectionKind> { ValorantSectionKind.Primary };
        if (HasAdsSection || (General.AdvancedOptions && !General.CopyPrimaryForAds))
        {
            list.Add(ValorantSectionKind.Ads);
        }

        if (HasSniperSection || General.AdvancedOptions)
        {
            list.Add(ValorantSectionKind.Sniper);
        }

        return list;
    }
}

public sealed class ValorantParseResult
{
    public bool IsSuccess { get; init; }
    public ValorantCrosshairCode? Code { get; init; }
    public List<string> Errors { get; init; } = [];
    public List<string> Warnings { get; init; } = [];

    public string CombinedErrorMessage => string.Join("; ", Errors);
}
