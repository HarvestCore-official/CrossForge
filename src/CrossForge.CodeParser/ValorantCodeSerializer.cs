using System.Globalization;
using CrossForge.CodeParser.Models;

namespace CrossForge.CodeParser;

/// <summary>
/// Canonical VALORANT share code serializer omitting default values and preserving unknown tokens.
/// </summary>
public sealed class ValorantCodeSerializer
{
    public string Serialize(ValorantCrosshairCode code)
    {
        var tokens = new List<string> { code.Version.ToString(CultureInfo.InvariantCulture) };

        // Section 0 (General)
        if (code.General.OverrideAllPrimary) AddPair(tokens, "c", "1");
        if (!code.General.CopyPrimaryForAds) AddPair(tokens, "p", "0");
        if (code.General.AdvancedOptions) AddPair(tokens, "s", "1");
        AppendUnknown(tokens, code, "0");

        // Section P (Primary)
        var pTokens = BuildReticleTokens(code.Primary, isPrimary: true, code, "P");
        if (pTokens.Count > 0)
        {
            tokens.Add("P");
            tokens.AddRange(pTokens);
        }

        // Section A (ADS) - emitted when Advanced Options On and Copy Primary Off (or explicitly present)
        if (code.General.AdvancedOptions && !code.General.CopyPrimaryForAds)
        {
            var aTokens = BuildReticleTokens(code.Ads, isPrimary: false, code, "A");
            if (aTokens.Count > 0)
            {
                tokens.Add("A");
                tokens.AddRange(aTokens);
            }
        }

        // Section S (Sniper) - emitted when Advanced Options On
        if (code.General.AdvancedOptions)
        {
            var sTokens = BuildSniperTokens(code.Sniper, code);
            if (sTokens.Count > 0)
            {
                tokens.Add("S");
                tokens.AddRange(sTokens);
            }
        }

        // Any extra unknown sections
        foreach (var (section, entries) in code.UnknownParameters)
        {
            if (section is "0" or "P" or "A" or "S" || entries.Count == 0)
            {
                continue;
            }

            tokens.Add(section);
            foreach (var (k, v) in entries)
            {
                AddPair(tokens, k, v);
            }
        }

        return string.Join(';', tokens);
    }

    private static List<string> BuildReticleTokens(
        ValorantReticleSettings r,
        bool isPrimary,
        ValorantCrosshairCode code,
        string sectionName)
    {
        var defaults = new ValorantReticleSettings();
        var list = new List<string>();

        if (r.ColorId != defaults.ColorId) AddPair(list, "c", r.ColorId.ToString(CultureInfo.InvariantCulture));
        if (r.Outlines != defaults.Outlines) AddPair(list, "h", BoolStr(r.Outlines));
        if (r.Outlines)
        {
            if (DiffFloat(r.OutlineOpacity, defaults.OutlineOpacity)) AddPair(list, "o", FormatFloat(r.OutlineOpacity));
            if (r.OutlineThickness != defaults.OutlineThickness) AddPair(list, "t", r.OutlineThickness.ToString(CultureInfo.InvariantCulture));
        }

        if (r.UseCustomColor != defaults.UseCustomColor) AddPair(list, "b", BoolStr(r.UseCustomColor));
        if ((r.UseCustomColor || r.ColorId == 8) &&
            !string.Equals(r.CustomColorHex, defaults.CustomColorHex, StringComparison.OrdinalIgnoreCase))
        {
            AddPair(list, "u", r.CustomColorHex.ToUpperInvariant());
        }

        if (r.CenterDot != defaults.CenterDot) AddPair(list, "d", BoolStr(r.CenterDot));
        if (r.CenterDot)
        {
            if (DiffFloat(r.CenterDotOpacity, defaults.CenterDotOpacity)) AddPair(list, "a", FormatFloat(r.CenterDotOpacity));
            if (r.CenterDotThickness != defaults.CenterDotThickness) AddPair(list, "z", r.CenterDotThickness.ToString(CultureInfo.InvariantCulture));
        }

        if (isPrimary)
        {
            if (r.ShowSpectatedPlayer != defaults.ShowSpectatedPlayer) AddPair(list, "s", BoolStr(r.ShowSpectatedPlayer));
            if (r.FadeWithFiringError != defaults.FadeWithFiringError) AddPair(list, "f", BoolStr(r.FadeWithFiringError));
        }

        if (r.OverrideFiringErrorOffset != defaults.OverrideFiringErrorOffset)
            AddPair(list, "m", BoolStr(r.OverrideFiringErrorOffset));

        AppendLineTokens(list, "0", r.InnerLines, defaults.InnerLines);
        AppendLineTokens(list, "1", r.OuterLines, defaults.OuterLines);
        AppendUnknown(list, code, sectionName);
        return list;
    }

    private static void AppendLineTokens(List<string> list, string prefix, ValorantLineSettings line, ValorantLineSettings def)
    {
        if (line.Enabled != def.Enabled) AddPair(list, $"{prefix}b", BoolStr(line.Enabled));
        if (DiffFloat(line.Opacity, def.Opacity)) AddPair(list, $"{prefix}a", FormatFloat(line.Opacity));
        if (line.HorizontalLength != def.HorizontalLength) AddPair(list, $"{prefix}l", line.HorizontalLength.ToString(CultureInfo.InvariantCulture));
        if (line.IndependentLengths != def.IndependentLengths) AddPair(list, $"{prefix}g", BoolStr(line.IndependentLengths));
        if (line.IndependentLengths && line.VerticalLength != def.VerticalLength)
            AddPair(list, $"{prefix}v", line.VerticalLength.ToString(CultureInfo.InvariantCulture));
        if (line.Thickness != def.Thickness) AddPair(list, $"{prefix}t", line.Thickness.ToString(CultureInfo.InvariantCulture));
        if (line.Offset != def.Offset) AddPair(list, $"{prefix}o", line.Offset.ToString(CultureInfo.InvariantCulture));
        if (line.MovementError != def.MovementError) AddPair(list, $"{prefix}m", BoolStr(line.MovementError));
        if (DiffFloat(line.MovementErrorMultiplier, def.MovementErrorMultiplier))
            AddPair(list, $"{prefix}s", FormatFloat(line.MovementErrorMultiplier));
        if (line.FiringError != def.FiringError) AddPair(list, $"{prefix}f", BoolStr(line.FiringError));
        if (DiffFloat(line.FiringErrorMultiplier, def.FiringErrorMultiplier))
            AddPair(list, $"{prefix}e", FormatFloat(line.FiringErrorMultiplier));
    }

    private static List<string> BuildSniperTokens(ValorantSniperSettings s, ValorantCrosshairCode code)
    {
        var def = new ValorantSniperSettings();
        var list = new List<string>();

        if (s.ColorId != def.ColorId) AddPair(list, "c", s.ColorId.ToString(CultureInfo.InvariantCulture));
        if (s.UseCustomColor != def.UseCustomColor) AddPair(list, "b", BoolStr(s.UseCustomColor));
        if ((s.UseCustomColor || s.ColorId == 8) &&
            !string.Equals(s.CustomColorHex, def.CustomColorHex, StringComparison.OrdinalIgnoreCase))
        {
            AddPair(list, "t", s.CustomColorHex.ToUpperInvariant());
        }

        if (s.CenterDot != def.CenterDot) AddPair(list, "d", BoolStr(s.CenterDot));
        if (s.CenterDot)
        {
            if (DiffFloat(s.CenterDotOpacity, def.CenterDotOpacity)) AddPair(list, "o", FormatFloat(s.CenterDotOpacity));
            if (DiffFloat(s.CenterDotThickness, def.CenterDotThickness)) AddPair(list, "s", FormatFloat(s.CenterDotThickness));
        }

        AppendUnknown(list, code, "S");
        return list;
    }

    private static void AppendUnknown(List<string> tokens, ValorantCrosshairCode code, string section)
    {
        if (!code.UnknownParameters.TryGetValue(section, out var dict))
        {
            return;
        }

        foreach (var (k, v) in dict)
        {
            AddPair(tokens, k, v);
        }
    }

    private static void AddPair(List<string> list, string key, string value)
    {
        list.Add(key);
        list.Add(value);
    }

    private static string BoolStr(bool val) => val ? "1" : "0";

    private static bool DiffFloat(float a, float b) => MathF.Abs(a - b) > 0.0005f;

    private static string FormatFloat(float value) =>
        MathF.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
}
