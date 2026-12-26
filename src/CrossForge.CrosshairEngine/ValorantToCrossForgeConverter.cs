using System.Globalization;
using CrossForge.CodeParser;
using CrossForge.CodeParser.Models;
using CrossForge.Core.Models;

namespace CrossForge.CrosshairEngine;

public sealed record ConversionOutput(
    CrosshairModel Model,
    ConversionReport Report);

/// <summary>
/// Converts parsed VALORANT crosshair codes into CrossForge's internal model with full compatibility reporting.
/// </summary>
public sealed class ValorantToCrossForgeConverter
{
    public ConversionOutput Convert(ValorantCrosshairCode code, ValorantSectionKind requestedSection = ValorantSectionKind.Primary)
    {
        var report = new ConversionReport { SectionUsed = requestedSection };

        var model = new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            Scale = 1.0f,
            RotationDegrees = 0f,
            ValorantMetadata = new ValorantImportMetadata
            {
                SelectedSection = requestedSection,
                AvailableSections = [.. code.GetAvailableSections()],
                OverrideAllPrimary = code.General.OverrideAllPrimary,
                UnknownParameters = CloneUnknown(code.UnknownParameters)
            }
        };

        // General 0 section reporting
        AddGeneralReports(code, requestedSection, report);

        if (requestedSection == ValorantSectionKind.Sniper)
        {
            ConvertSniper(code.Sniper, model, report);
        }
        else
        {
            var effectiveSection = requestedSection;
            var reticle = code.Primary;

            if (requestedSection == ValorantSectionKind.Ads)
            {
                if (code.General.CopyPrimaryForAds && !code.HasAdsSection)
                {
                    effectiveSection = ValorantSectionKind.Primary;
                    report.Items.Add(new ParameterConversionItem(
                        "A", "p", "Copy Primary Crosshair", "1",
                        ConversionSupportLevel.PartiallySupported,
                        "ADS ใช้ค่าเดียวกับ Primary ตามตัวเลือก 0:p=1 ของโค้ด (CrossForge แสดงผลแบบคงที่ ไม่สามารถตรวจจับการกดเล็ง ADS ในเกมอื่นอัตโนมัติ)"));
                }
                else
                {
                    reticle = code.Ads;
                }
            }

            ConvertReticle(reticle, effectiveSection == ValorantSectionKind.Ads ? "A" : "P", model, report);
        }

        // Preserve any unknown parameters transparently in the report
        foreach (var (section, entries) in code.UnknownParameters)
        {
            foreach (var (key, value) in entries)
            {
                report.Items.Add(new ParameterConversionItem(
                    section,
                    key,
                    $"Unknown Parameter ({section}:{key})",
                    value,
                    ConversionSupportLevel.Unsupported,
                    "พารามิเตอร์ที่ไม่รู้จักในเวอร์ชันปัจจุบัน — ระบบเก็บรักษาค่าไว้ใน Metadata แต่ไม่สามารถแสดงผลได้"));
            }
        }

        return new ConversionOutput(model, report);
    }

    public string? TryConvertToValorantCode(CrosshairModel model)
    {
        if (model.ShapeMode != CrosshairShapeMode.LinesAndDot)
        {
            return null;
        }

        var code = new ValorantCrosshairCode();
        var primary = code.Primary;

        primary.ColorId = 8;
        primary.UseCustomColor = true;
        primary.CustomColorHex = ToValorantRgbaHex(model.ColorHex, model.MasterOpacity);

        primary.Outlines = model.Outline.Enabled;
        primary.OutlineOpacity = Math.Clamp(model.Outline.Opacity, 0f, 1f);
        primary.OutlineThickness = Math.Clamp((int)MathF.Round(model.Outline.Thickness), 1, 6);

        primary.CenterDot = model.CenterDot.Enabled;
        primary.CenterDotOpacity = Math.Clamp(model.CenterDot.Opacity, 0f, 1f);
        primary.CenterDotThickness = Math.Clamp((int)MathF.Round(model.CenterDot.Thickness), 1, 6);

        primary.FadeWithFiringError = false;
        primary.InnerLines.Enabled = model.InnerLines.Enabled;
        primary.InnerLines.Opacity = Math.Clamp(model.InnerLines.Opacity, 0f, 1f);
        primary.InnerLines.HorizontalLength = Math.Clamp((int)MathF.Round(model.InnerLines.HorizontalLength), 0, 20);
        primary.InnerLines.VerticalLength = Math.Clamp((int)MathF.Round(model.InnerLines.VerticalLength), 0, 20);
        primary.InnerLines.IndependentLengths = model.InnerLines.IndependentLengths;
        primary.InnerLines.Thickness = Math.Clamp((int)MathF.Round(model.InnerLines.Thickness), 0, 10);
        primary.InnerLines.Offset = Math.Clamp((int)MathF.Round(model.InnerLines.Offset), 0, 20);
        primary.InnerLines.FiringError = false;
        primary.InnerLines.MovementError = false;

        primary.OuterLines.Enabled = model.OuterLines.Enabled;
        primary.OuterLines.Opacity = Math.Clamp(model.OuterLines.Opacity, 0f, 1f);
        primary.OuterLines.HorizontalLength = Math.Clamp((int)MathF.Round(model.OuterLines.HorizontalLength), 0, 10);
        primary.OuterLines.VerticalLength = Math.Clamp((int)MathF.Round(model.OuterLines.VerticalLength), 0, 10);
        primary.OuterLines.IndependentLengths = model.OuterLines.IndependentLengths;
        primary.OuterLines.Thickness = Math.Clamp((int)MathF.Round(model.OuterLines.Thickness), 0, 10);
        primary.OuterLines.Offset = Math.Clamp((int)MathF.Round(model.OuterLines.Offset), 0, 40);
        primary.OuterLines.MovementError = false;
        primary.OuterLines.FiringError = false;

        if (model.ValorantMetadata is not null)
        {
            code.General.OverrideAllPrimary = model.ValorantMetadata.OverrideAllPrimary;
            foreach (var (section, dict) in model.ValorantMetadata.UnknownParameters)
            {
                code.UnknownParameters[section] = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
            }
        }

        return new ValorantCodeSerializer().Serialize(code);
    }

    private static void AddGeneralReports(ValorantCrosshairCode code, ValorantSectionKind requestedSection, ConversionReport report)
    {
        if (code.General.AdvancedOptions)
        {
            report.Items.Add(new ParameterConversionItem(
                "0", "s", "Advanced Options", "1",
                ConversionSupportLevel.PartiallySupported,
                "เปิดใช้งานโหมด ADS/Sniper ในโค้ดต้นฉบับ แต่เนื่องจาก Overlay ภายนอกไม่อ่านสถานะอาวุธในเกม ผู้ใช้ต้องเลือก Section หรือสร้างโปรไฟล์แยกเอง"));
        }

        if (code.General.OverrideAllPrimary)
        {
            report.Items.Add(new ParameterConversionItem(
                "0", "c", "Override All Primary Crosshairs", "1",
                ConversionSupportLevel.Supported,
                "บันทึกค่าตั้งค่า Override All Primary ไว้เรียบร้อย (CrossForge ใช้เป้าที่เลือกเป็นโปรไฟล์หลักอยู่แล้ว)"));
        }

        if (code.HasAdsSection && requestedSection != ValorantSectionKind.Ads)
        {
            report.Items.Add(new ParameterConversionItem(
                "A", "*", "ADS Profile Section", "Present",
                ConversionSupportLevel.PartiallySupported,
                "โค้ดนี้มีข้อมูลเป้า ADS แยกอยู่ สามารถสลับเลือก Section เป็น ADS เพื่อสร้างเป็นอีกโปรไฟล์ได้"));
        }

        if (code.HasSniperSection && requestedSection != ValorantSectionKind.Sniper)
        {
            report.Items.Add(new ParameterConversionItem(
                "S", "*", "Sniper Scope Section", "Present",
                ConversionSupportLevel.PartiallySupported,
                "โค้ดนี้มีจุดเล็ง Sniper Scope แยกอยู่ สามารถสลับเลือก Section เป็น Sniper เพื่อนำเข้าได้"));
        }
    }

    private static void ConvertReticle(ValorantReticleSettings r, string section, CrosshairModel model, ConversionReport report)
    {
        var hexRgb = ValorantPresetColors.ResolveHexRgb(r.ColorId, r.UseCustomColor, r.CustomColorHex);
        var customAlpha = ValorantPresetColors.ResolveCustomColorAlpha(r.ColorId, r.UseCustomColor, r.CustomColorHex);
        model.ColorHex = hexRgb;
        model.MasterOpacity = customAlpha;

        var colorLabel = ValorantPresetColors.Presets.TryGetValue(r.ColorId, out var p)
            ? $"{p.Name} ({hexRgb})"
            : $"Custom ({hexRgb})";

        report.Items.Add(new ParameterConversionItem(
            section, "c", "Crosshair Color", colorLabel,
            ConversionSupportLevel.Supported,
            "แปลงสีหลักเป็นสีมาตรฐานของ CrossForge ครบถ้วน"));

        if (customAlpha < 0.999f)
        {
            report.Items.Add(new ParameterConversionItem(
                section, "u", "Custom Color Alpha", r.CustomColorHex,
                ConversionSupportLevel.Supported,
                $"แปลงค่าโปร่งใสจาก HEX RGBA ({Math.Round(customAlpha * 100)}%) เป็น Master Opacity"));
        }

        model.Outline = new OutlineSettings
        {
            Enabled = r.Outlines,
            Opacity = r.OutlineOpacity,
            Thickness = r.OutlineThickness,
            ColorHex = "#000000"
        };
        report.Items.Add(new ParameterConversionItem(
            section, "h/o/t", "Outlines",
            r.Outlines ? $"On (Opacity {r.OutlineOpacity:0.###}, Thickness {r.OutlineThickness})" : "Off",
            ConversionSupportLevel.Supported,
            "รองรับเส้นขอบสีดำ ความโปร่งใส และความหนาเต็มรูปแบบ"));

        model.CenterDot = new CenterDotSettings
        {
            Enabled = r.CenterDot,
            Opacity = r.CenterDotOpacity,
            Thickness = r.CenterDotThickness,
            IsCircular = false
        };
        report.Items.Add(new ParameterConversionItem(
            section, "d/a/z", "Center Dot",
            r.CenterDot ? $"On (Opacity {r.CenterDotOpacity:0.###}, Thickness {r.CenterDotThickness})" : "Off",
            ConversionSupportLevel.Supported,
            "รองรับจุดกลางเป้า ความโปร่งใส และขนาดเต็มรูปแบบ"));

        model.InnerLines = new LineGroupSettings
        {
            Enabled = r.InnerLines.Enabled,
            Opacity = r.InnerLines.Opacity,
            HorizontalLength = r.InnerLines.HorizontalLength,
            VerticalLength = r.InnerLines.EffectiveVerticalLength,
            IndependentLengths = r.InnerLines.IndependentLengths,
            Thickness = r.InnerLines.Thickness,
            Offset = r.InnerLines.Offset
        };
        report.Items.Add(new ParameterConversionItem(
            section, "0*", "Inner Lines",
            r.InnerLines.Enabled
                ? $"L={r.InnerLines.HorizontalLength}/{(r.InnerLines.IndependentLengths ? r.InnerLines.VerticalLength : r.InnerLines.HorizontalLength)}, T={r.InnerLines.Thickness}, O={r.InnerLines.Offset}, A={r.InnerLines.Opacity:0.##}"
                : "Off",
            ConversionSupportLevel.Supported,
            "รองรับความยาวแนวตั้ง/แนวนอนแบบแยกอิสระ ความหนา ระยะห่าง และความโปร่งใสครบถ้วน"));

        model.OuterLines = new LineGroupSettings
        {
            Enabled = r.OuterLines.Enabled,
            Opacity = r.OuterLines.Opacity,
            HorizontalLength = r.OuterLines.HorizontalLength,
            VerticalLength = r.OuterLines.EffectiveVerticalLength,
            IndependentLengths = r.OuterLines.IndependentLengths,
            Thickness = r.OuterLines.Thickness,
            Offset = r.OuterLines.Offset
        };
        report.Items.Add(new ParameterConversionItem(
            section, "1*", "Outer Lines",
            r.OuterLines.Enabled
                ? $"L={r.OuterLines.HorizontalLength}/{(r.OuterLines.IndependentLengths ? r.OuterLines.VerticalLength : r.OuterLines.HorizontalLength)}, T={r.OuterLines.Thickness}, O={r.OuterLines.Offset}, A={r.OuterLines.Opacity:0.##}"
                : "Off",
            ConversionSupportLevel.Supported,
            "รองรับเส้นรอบนอก ความยาวแนวตั้ง/แนวนอนแบบแยกอิสระ ความหนา ระยะห่าง และความโปร่งใส"));

        // Dynamic / telemetry-dependent features — honest reporting!
        var hasDynamic = r.InnerLines.MovementError || r.InnerLines.FiringError ||
                         r.OuterLines.MovementError || r.OuterLines.FiringError ||
                         r.FadeWithFiringError || r.OverrideFiringErrorOffset;

        if (hasDynamic)
        {
            report.Items.Add(new ParameterConversionItem(
                section, "0m/0f/1m/1f/f/m", "Movement & Firing Error Dynamics",
                $"Inner(M:{BoolLabel(r.InnerLines.MovementError)},F:{BoolLabel(r.InnerLines.FiringError)}) Outer(M:{BoolLabel(r.OuterLines.MovementError)},F:{BoolLabel(r.OuterLines.FiringError)})",
                ConversionSupportLevel.PartiallySupported,
                "ไม่สามารถจำลองแรงถีบ/การเคลื่อนที่จากตัวเกมอื่นได้จริงเนื่องจาก CrossForge เป็น External Overlay ที่ไม่อ่านหน่วยความจำเกม สามารถเปิด Manual Dynamic Mode ใน Designer เพื่อจำลองการขยายเป้าตอนคลิกซ้ายเองได้"));
        }

        if (section == "P" && !r.ShowSpectatedPlayer)
        {
            report.Items.Add(new ParameterConversionItem(
                "P", "s", "Show Crosshair of Spectated Player", "0",
                ConversionSupportLevel.Unsupported,
                "ฟังก์ชันเฉพาะของเกม VALORANT ขณะ Spectate เพื่อนร่วมทีม ไม่สามารถใช้งานบนเกมอื่นได้"));
        }
    }

    private static void ConvertSniper(ValorantSniperSettings s, CrosshairModel model, ConversionReport report)
    {
        var hexRgb = ValorantPresetColors.ResolveHexRgb(s.ColorId, s.UseCustomColor, s.CustomColorHex, "#FF0000");
        var customAlpha = ValorantPresetColors.ResolveCustomColorAlpha(s.ColorId, s.UseCustomColor, s.CustomColorHex);

        model.ColorHex = hexRgb;
        model.MasterOpacity = customAlpha;
        model.Outline.Enabled = false;
        model.InnerLines.Enabled = false;
        model.OuterLines.Enabled = false;
        model.CenterDot = new CenterDotSettings
        {
            Enabled = s.CenterDot,
            Opacity = s.CenterDotOpacity,
            Thickness = Math.Max(1.0f, s.CenterDotThickness * 2.0f),
            IsCircular = true
        };

        report.Items.Add(new ParameterConversionItem(
            "S", "c/b/t", "Sniper Scope Color", hexRgb,
            ConversionSupportLevel.Supported,
            "แปลงสีจุดเล็ง Sniper Scope เรียบร้อย"));

        report.Items.Add(new ParameterConversionItem(
            "S", "d/o/s", "Sniper Center Dot",
            s.CenterDot ? $"On (Opacity {s.CenterDotOpacity:0.###}, Thickness {s.CenterDotThickness:0.###})" : "Off",
            ConversionSupportLevel.Supported,
            "แปลงจุดกลาง Sniper Scope เป็น Center Dot ทรงกลม"));

        report.Items.Add(new ParameterConversionItem(
            "S", "scope", "Sniper Scope Overlay Frame", "VALORANT Scope",
            ConversionSupportLevel.Unsupported,
            "กรอบลำกล้อง Sniper Scope เฉพาะในตัวเกม VALORANT ไม่สามารถแสดงแทนระบบซูมของเกมอื่นได้ แสดงเฉพาะจุดเล็งกลางจอ"));
    }

    private static string BoolLabel(bool value) => value ? "On" : "Off";

    private static string ToValorantRgbaHex(string colorHex, float masterOpacity)
    {
        var clean = colorHex.Trim().TrimStart('#').ToUpperInvariant();
        if (clean.Length == 8)
        {
            clean = clean[2..]; // strip ARGB leading AA if present
        }
        else if (clean.Length != 6)
        {
            clean = "FFFFFF";
        }

        var alphaByte = (byte)Math.Clamp((int)MathF.Round(masterOpacity * 255f), 0, 255);
        return $"{clean}{alphaByte:X2}";
    }

    private static Dictionary<string, Dictionary<string, string>> CloneUnknown(
        Dictionary<string, Dictionary<string, string>> source)
    {
        var copy = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, entries) in source)
        {
            copy[section] = new Dictionary<string, string>(entries, StringComparer.OrdinalIgnoreCase);
        }

        return copy;
    }
}
