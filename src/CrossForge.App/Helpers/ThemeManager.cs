using System.Windows;
using System.Windows.Media;

namespace CrossForge.App.Helpers;

public sealed record AppThemeOption(
    string Id,
    string DisplayName,
    string SwatchPrimaryHex,
    string SwatchSurfaceHex)
{
    public override string ToString() => DisplayName;
}

public static class ThemeManager
{
    public const string DefaultThemeId = "CrossForgeCyan";

    public static event EventHandler<bool>? ThemeChanged;

    private sealed record ThemePalette(
        bool IsLight,
        string Canvas,
        string Sidebar,
        string Panel,
        string PanelGlass,
        string CardGlass,
        string SurfaceElevated,
        string SurfaceInput,
        string SurfaceHover,
        string BorderSubtle,
        string BorderGlass,
        string BorderStrong,
        string InkPrimary,
        string InkSecondary,
        string InkMuted,
        string InkOnPrimary,
        string Accent,
        string AccentHover,
        string AccentPressed,
        string AccentSubtle,
        string AccentBorder,
        string AccentText,
        string Success,
        string SuccessBg,
        string SuccessBorder,
        string Warning,
        string WarningBg,
        string WarningBorder,
        string Danger,
        string DangerBg,
        string DangerBorder,
        string HeroMid,
        string HeroEnd,
        string CtaStart,
        string CtaEnd,
        string CtaHoverStart,
        string CtaHoverEnd);

    public static IReadOnlyList<AppThemeOption> AvailableThemes { get; } =
    [
        new("CrossForgeCyan", "CrossForge Cyan", "#28B8E6", "#080B0F"),
        new("EmeraldSlate", "Emerald Dark", "#10B981", "#0B101B"),
        new("CleanLight", "Clean Light", "#0284C7", "#F1F5F9"),
        new("ValorantRed", "VALORANT Red", "#FF4655", "#180C12"),
        new("RoyalViolet", "Royal Violet", "#A855F7", "#160D2B"),
        new("MonochromeWhite", "Classic White & Black", "#111111", "#FFFFFF")
    ];

    private static readonly Dictionary<string, string> LegacyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ValorantCrimson"] = "ValorantRed",
        ["CobaltBlue"] = "CrossForgeCyan",
        ["MidnightBlue"] = "CrossForgeCyan",
        ["CyberViolet"] = "RoyalViolet",
        ["AmberForge"] = "ValorantRed",
        ["MonochromeClassic"] = "MonochromeWhite"
    };

    private static readonly Dictionary<string, ThemePalette> Palettes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CrossForgeCyan"] = new(
            false,
            "#080B0F", "#0C1016", "#11161E", "#DC11161E", "#C4151C26",
            "#1A222D", "#0A0E14", "#222D3B", "#1F2A37", "#592D4559", "#2E4154",
            "#F4F8FC", "#C2D0DD", "#7E91A4", "#051118",
            "#28B8E6", "#3CC8F5", "#1B9EC9", "#1F28B8E6", "#38C6F4", "#38C6F4",
            "#28B8E6", "#1E28B8E6", "#38C6F4",
            "#F59E0B", "#1FF59E0B", "#D97706",
            "#F87171", "#24EF4444", "#EF4444",
            "#0E1824", "#090F17", "#32C3F0", "#199CC9", "#48D0FA", "#24B1E0"),

        ["EmeraldSlate"] = new(
            false,
            "#0B101B", "#0E1524", "#121B2E", "#D6121B2E", "#BA162238",
            "#1A2740", "#0C1322", "#223354", "#243452", "#523B527A", "#344A73",
            "#F1F5F9", "#C2CFE0", "#8FA2BC", "#FFFFFF",
            "#129A74", "#16B085", "#0E7D5E", "#1F10B981", "#2EC49A", "#34D399",
            "#10B981", "#1E10B981", "#2EC49A",
            "#F59E0B", "#1FF59E0B", "#D97706",
            "#F87171", "#24EF4444", "#EF4444",
            "#101E36", "#0C1628", "#10B981", "#0D9488", "#15CA8E", "#11A89B"),

        ["CleanLight"] = new(
            true,
            "#F1F5F9", "#FFFFFF", "#FFFFFF", "#F5FFFFFF", "#F0FFFFFF",
            "#E2E8F0", "#F8FAFC", "#DCE4EE", "#CBD5E1", "#B0CBD5E1", "#94A3B8",
            "#0F172A", "#334155", "#64748B", "#FFFFFF",
            "#0284C7", "#0EA5E9", "#0369A1", "#1F0284C7", "#0EA5E9", "#0369A1",
            "#0284C7", "#1F0284C7", "#0EA5E9",
            "#B45309", "#1FF59E0B", "#D97706",
            "#DC2626", "#1FEF4444", "#EF4444",
            "#F8FAFC", "#E2E8F0", "#0EA5E9", "#0284C7", "#38BDF8", "#0369A1"),

        ["ValorantRed"] = new(
            false,
            "#180C12", "#211018", "#2B1520", "#D92B1520", "#C4321925",
            "#3B1C2A", "#150A0F", "#4B2436", "#4D2637", "#667A3B56", "#6B354D",
            "#FFF5F7", "#E6CCD2", "#BA959F", "#FFFFFF",
            "#E03A48", "#FF4655", "#BF2634", "#28FF4655", "#FF6B77", "#FF707C",
            "#22C55E", "#1F22C55E", "#34D399",
            "#F59E0B", "#22F59E0B", "#D97706",
            "#FF6B77", "#28EF4444", "#FF4655",
            "#24121C", "#1B0D14", "#FF4655", "#C82333", "#FF5C6A", "#E03A48"),

        ["RoyalViolet"] = new(
            false,
            "#160D2B", "#1F133B", "#2A1A4F", "#D92A1A4F", "#C432205E",
            "#3B266E", "#130B24", "#4D338C", "#452F7D", "#667A59C4", "#5F43A6",
            "#F7F4FF", "#D5CAF2", "#9E8ECC", "#FFFFFF",
            "#9333EA", "#A855F7", "#7E22CE", "#28A855F7", "#C084FC", "#C084FC",
            "#10B981", "#1E10B981", "#2EC49A",
            "#F59E0B", "#1FF59E0B", "#D97706",
            "#F87171", "#24EF4444", "#EF4444",
            "#28184D", "#1B1036", "#A855F7", "#7E22CE", "#C084FC", "#9333EA"),

        ["MonochromeWhite"] = new(
            true,
            "#FFFFFF", "#F4F4F5", "#FAFAFA", "#F5FAFAFA", "#F2FFFFFF",
            "#E4E4E7", "#FFFFFF", "#D4D4D8", "#D4D4D8", "#B0A1A1AA", "#A1A1AA",
            "#111111", "#3F3F46", "#71717A", "#FFFFFF",
            "#111111", "#27272A", "#000000", "#1A111111", "#52525B", "#111111",
            "#111111", "#18111111", "#52525B",
            "#B45309", "#1FF59E0B", "#D97706",
            "#DC2626", "#1FEF4444", "#EF4444",
            "#F4F4F5", "#E4E4E7", "#111111", "#27272A", "#27272A", "#3F3F46")
    };

    public static string NormalizeThemeId(string? themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId)) return DefaultThemeId;
        var clean = themeId.Trim();
        if (LegacyMap.TryGetValue(clean, out var mapped)) clean = mapped;
        return Palettes.ContainsKey(clean) ? clean : DefaultThemeId;
    }

    public static bool IsLightTheme(string? themeId) => Palettes[NormalizeThemeId(themeId)].IsLight;

    public static void ApplyTheme(string? themeId)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        var id = NormalizeThemeId(themeId);
        var p = Palettes[id];

        SetSolidBrush(resources, "BrushCanvas", p.Canvas);
        SetSolidBrush(resources, "BrushSidebar", p.Sidebar);
        SetSolidBrush(resources, "BrushPanel", p.Panel);
        SetSolidBrush(resources, "BrushPanelGlass", p.PanelGlass);
        SetSolidBrush(resources, "BrushCardGlass", p.CardGlass);
        SetSolidBrush(resources, "BrushSurfaceElevated", p.SurfaceElevated);
        SetSolidBrush(resources, "BrushSurfaceInput", p.SurfaceInput);
        SetSolidBrush(resources, "BrushSurfaceHover", p.SurfaceHover);
        SetSolidBrush(resources, "BrushBorderSubtle", p.BorderSubtle);
        SetSolidBrush(resources, "BrushBorderGlass", p.BorderGlass);
        SetSolidBrush(resources, "BrushBorderStrong", p.BorderStrong);

        SetSolidBrush(resources, "BrushInkPrimary", p.InkPrimary);
        SetSolidBrush(resources, "BrushInkSecondary", p.InkSecondary);
        SetSolidBrush(resources, "BrushInkMuted", p.InkMuted);
        SetSolidBrush(resources, "BrushInkOnPrimary", p.InkOnPrimary);

        SetSolidBrush(resources, "BrushAccent", p.Accent);
        SetSolidBrush(resources, "BrushAccentHover", p.AccentHover);
        SetSolidBrush(resources, "BrushAccentPressed", p.AccentPressed);
        SetSolidBrush(resources, "BrushAccentSubtle", p.AccentSubtle);
        SetSolidBrush(resources, "BrushAccentBorder", p.AccentBorder);
        SetSolidBrush(resources, "BrushAccentText", p.AccentText);

        SetSolidBrush(resources, "BrushSuccess", p.Success);
        SetSolidBrush(resources, "BrushSuccessBg", p.SuccessBg);
        SetSolidBrush(resources, "BrushSuccessBorder", p.SuccessBorder);

        SetSolidBrush(resources, "BrushWarning", p.Warning);
        SetSolidBrush(resources, "BrushWarningBg", p.WarningBg);
        SetSolidBrush(resources, "BrushWarningBorder", p.WarningBorder);

        SetSolidBrush(resources, "BrushDanger", p.Danger);
        SetSolidBrush(resources, "BrushDangerBg", p.DangerBg);
        SetSolidBrush(resources, "BrushDangerBorder", p.DangerBorder);

        SetGradientBrush(resources, "BrushHeroBackdrop", p.Canvas, p.HeroMid, p.HeroEnd);
        SetGradientBrush(resources, "BrushHeroCta", p.CtaStart, p.CtaEnd);
        SetGradientBrush(resources, "BrushHeroCtaHover", p.CtaHoverStart, p.CtaHoverEnd);

        ThemeChanged?.Invoke(null, p.IsLight);
    }

    private static void SetSolidBrush(ResourceDictionary resources, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        resources[key] = new SolidColorBrush(color);
    }

    private static void SetGradientBrush(ResourceDictionary resources, string key, params string[] hexStops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = hexStops.Length == 3 ? new Point(1, 1) : new Point(1, 0)
        };
        for (int i = 0; i < hexStops.Length; i++)
        {
            double offset = hexStops.Length == 1 ? 0 : (double)i / (hexStops.Length - 1);
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hexStops[i]), offset));
        }
        resources[key] = brush;
    }
}
