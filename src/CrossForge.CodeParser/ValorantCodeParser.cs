using System.Globalization;
using CrossForge.CodeParser.Models;

namespace CrossForge.CodeParser;

/// <summary>
/// Strict stateful parser for VALORANT crosshair profile codes (Patch 4.05+ / VCRDB format).
/// </summary>
public sealed class ValorantCodeParser
{
    private static readonly HashSet<string> KnownSectionMarkers = new(StringComparer.Ordinal) { "P", "A", "S" };

    public ValorantParseResult Parse(string? rawInput)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            errors.Add("Share code is empty.");
            return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
        }

        var trimmed = rawInput.Trim();
        if (trimmed.Contains('\r') || trimmed.Contains('\n'))
        {
            trimmed = trimmed.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        }

        if (trimmed.Contains(' ') || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Input contains whitespace or URL formatting; extract the crosshair code first.");
            return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
        }

        var tokens = trimmed.Split(';');
        if (tokens.Length == 0 || tokens.Any(string.IsNullOrEmpty))
        {
            errors.Add("Share code contains empty semicolon segments.");
            return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
        }

        if (!int.TryParse(tokens[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var version))
        {
            errors.Add($"Invalid code version header '{tokens[0]}'. Expected '0'.");
            return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
        }

        if (version != 0)
        {
            errors.Add($"Unsupported VALORANT crosshair code version '{version}'. Only version '0' is supported.");
            return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
        }

        var code = new ValorantCrosshairCode
        {
            RawCode = trimmed,
            Version = version
        };

        var currentSection = "0";
        var index = 1;

        while (index < tokens.Length)
        {
            var token = tokens[index];

            if (KnownSectionMarkers.Contains(token))
            {
                currentSection = token;
                switch (token)
                {
                    case "P":
                        code.HasPrimarySection = true;
                        break;
                    case "A":
                        code.HasAdsSection = true;
                        break;
                    case "S":
                        code.HasSniperSection = true;
                        break;
                }

                index++;
                continue;
            }

            if (token.Length == 1 && char.IsUpper(token[0]))
            {
                currentSection = token;
                warnings.Add($"Preserved unrecognized section marker '{token}'.");
                index++;
                continue;
            }

            if (index + 1 >= tokens.Length)
            {
                errors.Add($"Key '{token}' in section '{currentSection}' is missing a value.");
                return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
            }

            var value = tokens[index + 1];
            if (KnownSectionMarkers.Contains(value))
            {
                errors.Add($"Key '{token}' in section '{currentSection}' is missing a value before section '{value}'.");
                return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
            }

            RecordExplicitToken(code, currentSection, token, value);

            switch (currentSection)
            {
                case "0":
                    ApplyGeneralToken(code, token, value, errors, warnings);
                    break;
                case "P":
                    ApplyReticleToken(code, "P", code.Primary, token, value, allowPrimaryOnlyKeys: true, errors, warnings);
                    break;
                case "A":
                    ApplyReticleToken(code, "A", code.Ads, token, value, allowPrimaryOnlyKeys: false, errors, warnings);
                    break;
                case "S":
                    ApplySniperToken(code, token, value, errors, warnings);
                    break;
                default:
                    RecordUnknown(code, currentSection, token, value);
                    break;
            }

            if (errors.Count > 0)
            {
                return new ValorantParseResult { IsSuccess = false, Errors = errors, Warnings = warnings };
            }

            index += 2;
        }

        SyncLinkedLineLengths(code.Primary.InnerLines);
        SyncLinkedLineLengths(code.Primary.OuterLines);
        SyncLinkedLineLengths(code.Ads.InnerLines);
        SyncLinkedLineLengths(code.Ads.OuterLines);

        return new ValorantParseResult
        {
            IsSuccess = true,
            Code = code,
            Errors = errors,
            Warnings = warnings
        };
    }

    private static void SyncLinkedLineLengths(ValorantLineSettings line)
    {
        if (!line.IndependentLengths)
        {
            line.VerticalLength = line.HorizontalLength;
        }
    }

    private static void ApplyGeneralToken(
        ValorantCrosshairCode code,
        string key,
        string value,
        List<string> errors,
        List<string> warnings)
    {
        switch (key)
        {
            case "s":
                code.General.AdvancedOptions = ParseBool(value, "0:s", errors);
                break;
            case "p":
                code.General.CopyPrimaryForAds = ParseBool(value, "0:p", errors);
                break;
            case "c":
                code.General.OverrideAllPrimary = ParseBool(value, "0:c", errors);
                break;
            default:
                warnings.Add($"Preserved unknown general parameter '0:{key}={value}'.");
                RecordUnknown(code, "0", key, value);
                break;
        }
    }

    private static void ApplyReticleToken(
        ValorantCrosshairCode code,
        string sectionName,
        ValorantReticleSettings target,
        string key,
        string value,
        bool allowPrimaryOnlyKeys,
        List<string> errors,
        List<string> warnings)
    {
        var label = $"{sectionName}:{key}";
        switch (key)
        {
            case "s" when allowPrimaryOnlyKeys:
                target.ShowSpectatedPlayer = ParseBool(value, label, errors);
                break;
            case "f" when allowPrimaryOnlyKeys:
                target.FadeWithFiringError = ParseBool(value, label, errors);
                break;
            case "c":
                target.ColorId = ParseIntClamped(value, 0, 8, label, errors, warnings);
                if (target.ColorId == 8) target.UseCustomColor = true;
                break;
            case "b":
                target.UseCustomColor = ParseBool(value, label, errors);
                break;
            case "u":
                if (!ValorantPresetColors.TryNormalizeRgbaHex(value, out var normalizedHex))
                {
                    errors.Add($"Invalid custom color hex '{value}' for {label}. Expected 6 or 8 hex characters.");
                    return;
                }
                target.CustomColorHex = normalizedHex;
                break;
            case "h":
                target.Outlines = ParseBool(value, label, errors);
                break;
            case "o":
                target.OutlineOpacity = ParseFloatClamped(value, 0f, 1f, label, errors, warnings);
                break;
            case "t":
                target.OutlineThickness = ParseIntClamped(value, 1, 6, label, errors, warnings);
                break;
            case "d":
                target.CenterDot = ParseBool(value, label, errors);
                break;
            case "a":
                target.CenterDotOpacity = ParseFloatClamped(value, 0f, 1f, label, errors, warnings);
                break;
            case "z":
                target.CenterDotThickness = ParseIntClamped(value, 1, 6, label, errors, warnings);
                break;
            case "m":
                target.OverrideFiringErrorOffset = ParseBool(value, label, errors);
                break;

            // Inner lines (0*)
            case "0b":
                target.InnerLines.Enabled = ParseBool(value, label, errors);
                break;
            case "0a":
                target.InnerLines.Opacity = ParseFloatClamped(value, 0f, 1f, label, errors, warnings);
                break;
            case "0l":
                target.InnerLines.HorizontalLength = ParseIntClamped(value, 0, 20, label, errors, warnings);
                break;
            case "0v":
                target.InnerLines.VerticalLength = ParseIntClamped(value, 0, 20, label, errors, warnings);
                break;
            case "0g":
                target.InnerLines.IndependentLengths = ParseBool(value, label, errors);
                break;
            case "0t":
                target.InnerLines.Thickness = ParseIntClamped(value, 0, 10, label, errors, warnings);
                break;
            case "0o":
                target.InnerLines.Offset = ParseIntClamped(value, 0, 20, label, errors, warnings);
                break;
            case "0m":
                target.InnerLines.MovementError = ParseBool(value, label, errors);
                break;
            case "0s":
                target.InnerLines.MovementErrorMultiplier = ParseFloatClamped(value, 0f, 3f, label, errors, warnings);
                break;
            case "0f":
                target.InnerLines.FiringError = ParseBool(value, label, errors);
                break;
            case "0e":
                target.InnerLines.FiringErrorMultiplier = ParseFloatClamped(value, 0f, 3f, label, errors, warnings);
                break;

            // Outer lines (1*)
            case "1b":
                target.OuterLines.Enabled = ParseBool(value, label, errors);
                break;
            case "1a":
                target.OuterLines.Opacity = ParseFloatClamped(value, 0f, 1f, label, errors, warnings);
                break;
            case "1l":
                target.OuterLines.HorizontalLength = ParseIntClamped(value, 0, 10, label, errors, warnings);
                break;
            case "1v":
                target.OuterLines.VerticalLength = ParseIntClamped(value, 0, 10, label, errors, warnings);
                break;
            case "1g":
                target.OuterLines.IndependentLengths = ParseBool(value, label, errors);
                break;
            case "1t":
                target.OuterLines.Thickness = ParseIntClamped(value, 0, 10, label, errors, warnings);
                break;
            case "1o":
                target.OuterLines.Offset = ParseIntClamped(value, 0, 40, label, errors, warnings);
                break;
            case "1m":
                target.OuterLines.MovementError = ParseBool(value, label, errors);
                break;
            case "1s":
                target.OuterLines.MovementErrorMultiplier = ParseFloatClamped(value, 0f, 3f, label, errors, warnings);
                break;
            case "1f":
                target.OuterLines.FiringError = ParseBool(value, label, errors);
                break;
            case "1e":
                target.OuterLines.FiringErrorMultiplier = ParseFloatClamped(value, 0f, 3f, label, errors, warnings);
                break;

            default:
                warnings.Add($"Preserved unknown parameter '{label}={value}'.");
                RecordUnknown(code, sectionName, key, value);
                break;
        }
    }

    private static void ApplySniperToken(
        ValorantCrosshairCode code,
        string key,
        string value,
        List<string> errors,
        List<string> warnings)
    {
        var label = $"S:{key}";
        switch (key)
        {
            case "c":
                code.Sniper.ColorId = ParseIntClamped(value, 0, 8, label, errors, warnings);
                if (code.Sniper.ColorId == 8) code.Sniper.UseCustomColor = true;
                break;
            case "b":
                code.Sniper.UseCustomColor = ParseBool(value, label, errors);
                break;
            case "t":
                if (!ValorantPresetColors.TryNormalizeRgbaHex(value, out var normalizedHex))
                {
                    errors.Add($"Invalid sniper custom color hex '{value}' for {label}. Expected 6 or 8 hex characters.");
                    return;
                }
                code.Sniper.CustomColorHex = normalizedHex;
                break;
            case "d":
                code.Sniper.CenterDot = ParseBool(value, label, errors);
                break;
            case "o":
                code.Sniper.CenterDotOpacity = ParseFloatClamped(value, 0f, 1f, label, errors, warnings);
                break;
            case "s":
                code.Sniper.CenterDotThickness = ParseFloatClamped(value, 0f, 4f, label, errors, warnings);
                break;
            default:
                warnings.Add($"Preserved unknown sniper parameter '{label}={value}'.");
                RecordUnknown(code, "S", key, value);
                break;
        }
    }

    private static bool ParseBool(string raw, string label, List<string> errors)
    {
        if (raw == "1") return true;
        if (raw == "0") return false;
        errors.Add($"Invalid boolean '{raw}' for {label}. Expected '0' or '1'.");
        return false;
    }

    private static int ParseIntClamped(string raw, int min, int max, string label, List<string> errors, List<string> warnings)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            errors.Add($"Invalid integer '{raw}' for {label}.");
            return min;
        }

        if (parsed < min || parsed > max)
        {
            warnings.Add($"Clamped {label} value {parsed} into [{min}..{max}].");
            return Math.Clamp(parsed, min, max);
        }

        return parsed;
    }

    private static float ParseFloatClamped(string raw, float min, float max, string label, List<string> errors, List<string> warnings)
    {
        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            float.IsNaN(parsed) || float.IsInfinity(parsed))
        {
            errors.Add($"Invalid number '{raw}' for {label}.");
            return min;
        }

        if (parsed < min || parsed > max)
        {
            warnings.Add($"Clamped {label} value {parsed.ToString(CultureInfo.InvariantCulture)} into [{min}..{max}].");
            return Math.Clamp(parsed, min, max);
        }

        return parsed;
    }

    private static void RecordExplicitToken(ValorantCrosshairCode code, string section, string key, string value)
    {
        if (!code.ExplicitTokensBySection.TryGetValue(section, out var sectionDict))
        {
            sectionDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            code.ExplicitTokensBySection[section] = sectionDict;
        }

        sectionDict[key] = value;
    }

    private static void RecordUnknown(ValorantCrosshairCode code, string section, string key, string value)
    {
        if (!code.UnknownParameters.TryGetValue(section, out var sectionDict))
        {
            sectionDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            code.UnknownParameters[section] = sectionDict;
        }

        sectionDict[key] = value;
    }
}
