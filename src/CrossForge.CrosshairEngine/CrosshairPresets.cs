using CrossForge.CodeParser;
using CrossForge.Core.Models;

namespace CrossForge.CrosshairEngine;

/// <summary>
/// Built-in CrossForge presets and curated starter VALORANT profiles parsed from authentic VCRDB codes.
/// </summary>
public static class CrosshairPresets
{
    public sealed record PresetDefinition(string Key, string DisplayName, string Category, CrosshairModel Model);

    public static IReadOnlyList<PresetDefinition> GetDesignerPresets() =>
    [
        new("small-dot", "Small Dot", "Dot", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            ColorHex = "#00FFFF",
            CenterDot = new CenterDotSettings { Enabled = true, Thickness = 3f, Opacity = 1f, IsCircular = true },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.8f },
            InnerLines = new LineGroupSettings { Enabled = false },
            OuterLines = new LineGroupSettings { Enabled = false }
        }),
        new("classic-cross", "Classic Cross", "Classic", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            ColorHex = "#00FF00",
            CenterDot = new CenterDotSettings { Enabled = false },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.65f },
            InnerLines = new LineGroupSettings { Enabled = true, HorizontalLength = 5, VerticalLength = 5, Thickness = 2, Offset = 2, Opacity = 1f },
            OuterLines = new LineGroupSettings { Enabled = false }
        }),
        new("thin-cross", "Thin Cross", "Precision", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            ColorHex = "#FFFFFF",
            CenterDot = new CenterDotSettings { Enabled = false },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.45f },
            InnerLines = new LineGroupSettings { Enabled = true, HorizontalLength = 3, VerticalLength = 3, Thickness = 1, Offset = 1, Opacity = 1f },
            OuterLines = new LineGroupSettings { Enabled = false }
        }),
        new("circle", "Circle", "Geometric", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.Circle,
            ColorHex = "#00FFFF",
            CenterDot = new CenterDotSettings { Enabled = true, Thickness = 2f, Opacity = 1f, IsCircular = true },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.6f },
            ShapeGeometry = new ShapeGeometrySettings { Radius = 9f, Thickness = 1.5f, Filled = false }
        }),
        new("square", "Square", "Geometric", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.Square,
            ColorHex = "#FFFF00",
            CenterDot = new CenterDotSettings { Enabled = false },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.6f },
            ShapeGeometry = new ShapeGeometrySettings { Radius = 7f, Thickness = 1.5f, CornerRadius = 0f, Filled = false }
        }),
        new("diamond", "Diamond", "Geometric", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.Diamond,
            ColorHex = "#FF00FF",
            CenterDot = new CenterDotSettings { Enabled = true, Thickness = 2f, Opacity = 1f, IsCircular = false },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.6f },
            ShapeGeometry = new ShapeGeometrySettings { Radius = 8f, Thickness = 1.5f, Filled = false }
        }),
        new("hollow-cross", "Hollow Cross", "Geometric", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.HollowCross,
            ColorHex = "#FFFFFF",
            CenterDot = new CenterDotSettings { Enabled = false },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.7f },
            ShapeGeometry = new ShapeGeometrySettings { Radius = 9f, Thickness = 2f, Gap = 2.5f, Filled = false }
        }),
        new("minimalist", "Minimalist", "Precision", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            ColorHex = "#FFFFFF",
            MasterOpacity = 0.9f,
            CenterDot = new CenterDotSettings { Enabled = false },
            Outline = new OutlineSettings { Enabled = false },
            InnerLines = new LineGroupSettings { Enabled = true, HorizontalLength = 2, VerticalLength = 2, Thickness = 1, Offset = 2, Opacity = 0.9f },
            OuterLines = new LineGroupSettings { Enabled = false }
        }),
        new("custom-shapes", "T-Cross (Custom Shape)", "Geometric", new CrosshairModel
        {
            ShapeMode = CrosshairShapeMode.LinesAndDot,
            ColorHex = "#7FFF00",
            RotationDegrees = 45f,
            CenterDot = new CenterDotSettings { Enabled = true, Thickness = 2f, Opacity = 1f, IsCircular = true },
            Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.65f },
            InnerLines = new LineGroupSettings { Enabled = true, HorizontalLength = 4, VerticalLength = 4, Thickness = 2, Offset = 3, Opacity = 1f },
            OuterLines = new LineGroupSettings { Enabled = false }
        })
    ];

    public static IReadOnlyList<CrosshairProfile> CreateStarterProfiles()
    {
        var now = DateTimeOffset.UtcNow;
        var list = new List<CrosshairProfile>();
        var parser = new ValorantCodeParser();
        var converter = new ValorantToCrossForgeConverter();

        // Starter 1-3: Real VALORANT pro/popular codes from VCRDB
        var starterCodes = new (string Id, string Name, string Category, bool Fav, string Code)[]
        {
            ("starter-tenz", "TenZ (VALORANT)", "VALORANT Pro", true, "0;s;1;P;c;5;h;0;m;1;0l;4;0o;2;0a;1;0f;0;1b;0;S;c;4;o;1"),
            ("starter-florescent", "Florescent (VALORANT)", "VALORANT Pro", true, "0;s;1;P;c;8;h;0;b;1;f;0;0l;2;0o;1;0a;1;0f;0;1b;0"),
            ("starter-aspas", "Aspas Dot (VALORANT)", "VALORANT Pro", true, "0;P;c;5;o;1;d;1;z;3;f;0;0b;0;1b;0")
        };

        foreach (var item in starterCodes)
        {
            var parsed = parser.Parse(item.Code);
            if (parsed.IsSuccess && parsed.Code is not null)
            {
                var converted = converter.Convert(parsed.Code, ValorantSectionKind.Primary);
                list.Add(new CrosshairProfile
                {
                    Id = item.Id,
                    Name = item.Name,
                    Category = item.Category,
                    IsFavorite = item.Fav,
                    Source = CrosshairSource.ValorantImport,
                    OriginalValorantCode = item.Code,
                    Settings = converted.Model,
                    CreatedAtUtc = now,
                    ModifiedAtUtc = now
                });
            }
        }

        // Include core presets in library on first launch
        foreach (var preset in GetDesignerPresets())
        {
            list.Add(new CrosshairProfile
            {
                Id = $"preset-{preset.Key}",
                Name = preset.DisplayName,
                Category = preset.Category,
                IsFavorite = preset.Key is "classic-cross" or "small-dot",
                Source = CrosshairSource.Preset,
                Settings = preset.Model.Clone(),
                CreatedAtUtc = now,
                ModifiedAtUtc = now
            });
        }

        return list;
    }

    /// <summary>
    /// Expanded 22-item built-in gallery catalog shown exclusively in the Preset Gallery tab (kept separate from user-saved crosshairs).
    /// </summary>
    public static IReadOnlyList<CrosshairProfile> GetBuiltInGalleryCatalog()
    {
        var now = DateTimeOffset.UtcNow;
        var list = new List<CrosshairProfile>();
        var parser = new ValorantCodeParser();
        var converter = new ValorantToCrossForgeConverter();

        var proCodes = new (string Id, string Name, string Category, bool Fav, string Code)[]
        {
            ("starter-tenz", "TenZ (VALORANT)", "VALORANT Pro", true, "0;s;1;P;c;5;h;0;m;1;0l;4;0o;2;0a;1;0f;0;1b;0;S;c;4;o;1"),
            ("starter-florescent", "Florescent (VALORANT)", "VALORANT Pro", true, "0;s;1;P;c;8;h;0;b;1;f;0;0l;2;0o;1;0a;1;0f;0;1b;0"),
            ("starter-aspas", "Aspas Dot (VALORANT)", "VALORANT Pro", true, "0;P;c;5;o;1;d;1;z;3;f;0;0b;0;1b;0"),
            ("gallery-demon1", "Demon1 Tiny Dot", "VALORANT Pro", false, "0;s;1;P;o;1;d;1;m;1;0b;0;1b;0"),
            ("gallery-yay", "Yay White Plus", "VALORANT Pro", false, "0;P;h;0;f;0;0l;4;0o;0;0a;1;0f;0;1b;0"),
            ("gallery-scream", "ScreaM Cyan Dot", "VALORANT Pro", false, "0;P;c;5;o;0.286;d;1;f;0;0t;0;0l;0;0o;0;0a;0;0f;0;1b;0"),
            ("gallery-boaster", "Boaster Green Cross", "VALORANT Pro", false, "0;s;1;P;c;1;o;1;d;1;0l;0;0o;2;0a;1;0f;0;1t;0;1l;0;1o;0;1a;0"),
            ("gallery-forsaken", "f0rsakeN Cyan", "VALORANT Pro", false, "0;s;1;P;c;5;o;1;0t;1;0l;1;0o;4;0a;1;0f;0;1t;1;1l;1;1o;3;1a;0;1m;0;1f;0"),
            ("gallery-alfajer", "Alfajer Small Cross", "VALORANT Pro", false, "0;s;1;P;c;5;o;1;d;1;z;3;0b;0;1b;0"),
            ("gallery-chronicle", "Chronicle Crisp White", "VALORANT Pro", false, "0;P;c;7;o;1;f;0;0t;1;0l;3;0v;3;0o;2;0a;1;0f;0;1b;0")
        };

        foreach (var item in proCodes)
        {
            var parsed = parser.Parse(item.Code);
            if (parsed.IsSuccess && parsed.Code is not null)
            {
                var converted = converter.Convert(parsed.Code, ValorantSectionKind.Primary);
                list.Add(new CrosshairProfile
                {
                    Id = item.Id,
                    Name = item.Name,
                    Category = item.Category,
                    IsFavorite = item.Fav,
                    Source = CrosshairSource.ValorantImport,
                    OriginalValorantCode = item.Code,
                    Settings = converted.Model,
                    CreatedAtUtc = now,
                    ModifiedAtUtc = now
                });
            }
        }

        foreach (var preset in GetDesignerPresets())
        {
            list.Add(new CrosshairProfile
            {
                Id = $"preset-{preset.Key}",
                Name = preset.DisplayName,
                Category = preset.Category,
                IsFavorite = preset.Key is "classic-cross" or "small-dot",
                Source = CrosshairSource.Preset,
                Settings = preset.Model.Clone(),
                CreatedAtUtc = now,
                ModifiedAtUtc = now
            });
        }

        list.Add(new CrosshairProfile
        {
            Id = "gallery-micro-plus",
            Name = "Micro Plus 1px Green",
            Category = "Precision",
            Source = CrosshairSource.Preset,
            CreatedAtUtc = now,
            ModifiedAtUtc = now,
            Settings = new CrosshairModel
            {
                ShapeMode = CrosshairShapeMode.LinesAndDot,
                ColorHex = "#00FF00",
                CenterDot = new CenterDotSettings { Enabled = false },
                Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.65f },
                InnerLines = new LineGroupSettings { Enabled = true, HorizontalLength = 3f, VerticalLength = 3f, Thickness = 1f, Offset = 0f, Opacity = 1f },
                OuterLines = new LineGroupSettings { Enabled = false }
            }
        });

        list.Add(new CrosshairProfile
        {
            Id = "gallery-white-box",
            Name = "Hollow Micro Box",
            Category = "Geometric",
            Source = CrosshairSource.Preset,
            CreatedAtUtc = now,
            ModifiedAtUtc = now,
            Settings = new CrosshairModel
            {
                ShapeMode = CrosshairShapeMode.Square,
                ColorHex = "#FFFFFF",
                CenterDot = new CenterDotSettings { Enabled = true, Thickness = 1.5f, Opacity = 1f, IsCircular = false },
                Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.7f },
                ShapeGeometry = new ShapeGeometrySettings { Radius = 5f, Thickness = 1f, CornerRadius = 0f, Filled = false }
            }
        });

        list.Add(new CrosshairProfile
        {
            Id = "gallery-red-tactical",
            Name = "Red Dot Precision",
            Category = "Dot",
            Source = CrosshairSource.Preset,
            CreatedAtUtc = now,
            ModifiedAtUtc = now,
            Settings = new CrosshairModel
            {
                ShapeMode = CrosshairShapeMode.LinesAndDot,
                ColorHex = "#FF2E43",
                CenterDot = new CenterDotSettings { Enabled = true, Thickness = 3f, Opacity = 1f, IsCircular = false },
                Outline = new OutlineSettings { Enabled = true, Thickness = 1f, Opacity = 0.85f },
                InnerLines = new LineGroupSettings { Enabled = false },
                OuterLines = new LineGroupSettings { Enabled = false }
            }
        });

        return list;
    }
}
