using System.Text.Json.Serialization;

namespace CrossForge.Core.Models;

/// <summary>
/// Persisted user crosshair profile stored in the SQLite library and JSON backups.
/// </summary>
public sealed class CrosshairProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled Crosshair";
    public string Category { get; set; } = "General";
    public bool IsFavorite { get; set; }
    public CrosshairSource Source { get; set; } = CrosshairSource.Custom;
    public string? OriginalValorantCode { get; set; }
    public string? AssociatedGameExe { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public CrosshairModel Settings { get; set; } = new();

    [JsonIgnore]
    public bool IsBuiltInGalleryItem =>
        Source == CrosshairSource.Preset ||
        Id.StartsWith("starter-", StringComparison.OrdinalIgnoreCase) ||
        Id.StartsWith("preset-", StringComparison.OrdinalIgnoreCase) ||
        Id.StartsWith("gallery-", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Name;

    public CrosshairProfile Clone(bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid().ToString("N") : Id,
        Name = Name,
        Category = Category,
        IsFavorite = IsFavorite,
        Source = Source,
        OriginalValorantCode = OriginalValorantCode,
        AssociatedGameExe = AssociatedGameExe,
        CreatedAtUtc = newId ? DateTimeOffset.UtcNow : CreatedAtUtc,
        ModifiedAtUtc = newId ? DateTimeOffset.UtcNow : ModifiedAtUtc,
        Settings = Settings.Clone()
    };
}

/// <summary>
/// Backup envelope for exporting and importing CrossForge crosshair libraries safely.
/// </summary>
public sealed class CrosshairLibraryExport
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ApplicationVersion { get; set; } = "1.0.0";
    public List<CrosshairProfile> Profiles { get; set; } = [];
}
