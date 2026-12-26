using CrossForge.Core.Models;

namespace CrossForge.CodeParser;

/// <summary>
/// Authoritative VALORANT preset crosshair color table verified against VCRDB Crosshair Builder.
/// </summary>
public static class ValorantPresetColors
{
    public static readonly IReadOnlyDictionary<int, (string Name, string HexRgb)> Presets =
        new Dictionary<int, (string Name, string HexRgb)>
        {
            [0] = ("White", "#FFFFFF"),
            [1] = ("Green", "#00FF00"),
            [2] = ("Yellow Green", "#7FFF00"),
            [3] = ("Green Yellow", "#DFFF00"),
            [4] = ("Yellow", "#FFFF00"),
            [5] = ("Cyan", "#00FFFF"),
            [6] = ("Pink", "#FF00FF"),
            [7] = ("Red", "#FF0000")
        };

    public static string ResolveHexRgb(int colorId, bool useCustomColor, string customHexRgba, string fallbackHexRgb = "#FFFFFF")
    {
        if (colorId == 8 || useCustomColor)
        {
            return TryNormalizeRgbaHex(customHexRgba, out var normalized)
                ? $"#{normalized[..6]}"
                : fallbackHexRgb;
        }

        return Presets.TryGetValue(colorId, out var preset) ? preset.HexRgb : fallbackHexRgb;
    }

    public static float ResolveCustomColorAlpha(int colorId, bool useCustomColor, string customHexRgba)
    {
        if ((colorId == 8 || useCustomColor) && TryNormalizeRgbaHex(customHexRgba, out var normalized))
        {
            var alphaByte = Convert.ToByte(normalized[6..8], 16);
            return alphaByte / 255.0f;
        }

        return 1.0f;
    }

    public static bool TryNormalizeRgbaHex(string? raw, out string normalizedRgba8)
    {
        normalizedRgba8 = "FFFFFFFF";
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim().TrimStart('#').ToUpperInvariant();
        if (trimmed.Length == 6 && IsHex(trimmed))
        {
            normalizedRgba8 = trimmed + "FF";
            return true;
        }

        if (trimmed.Length == 8 && IsHex(trimmed))
        {
            normalizedRgba8 = trimmed;
            return true;
        }

        return false;
    }

    private static bool IsHex(string value)
    {
        foreach (var ch in value)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
