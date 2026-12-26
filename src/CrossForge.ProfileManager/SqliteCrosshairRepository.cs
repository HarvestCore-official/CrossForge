using System.Text.Json;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using Microsoft.Data.Sqlite;

namespace CrossForge.ProfileManager;

public sealed class SqliteCrosshairRepository : ICrosshairRepository
{
    private static readonly JsonSerializerOptions BackupJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly SqliteDatabaseInitializer _db;
    private bool _initialized;

    public SqliteCrosshairRepository(SqliteDatabaseInitializer db)
    {
        _db = db;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized) return;
        await _db.InitializeAsync(cancellationToken);
        _initialized = true;
    }

    public async Task<IReadOnlyList<CrosshairProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var conn = _db.CreateConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, Name, Category, IsFavorite, Source, OriginalValorantCode, AssociatedGameExe, CreatedAtUtc, ModifiedAtUtc, SettingsJson FROM CrosshairProfiles ORDER BY IsFavorite DESC, ModifiedAtUtc DESC;",
            conn);

        var list = new List<CrosshairProfile>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadProfile(reader));
        }
        return list;
    }

    public async Task<CrosshairProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var conn = _db.CreateConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, Name, Category, IsFavorite, Source, OriginalValorantCode, AssociatedGameExe, CreatedAtUtc, ModifiedAtUtc, SettingsJson FROM CrosshairProfiles WHERE Id = @Id LIMIT 1;",
            conn);
        cmd.Parameters.AddWithValue("@Id", id);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadProfile(reader) : null;
    }

    public async Task SaveAsync(CrosshairProfile profile, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(profile.Id))
        {
            profile.Id = Guid.NewGuid().ToString("N");
        }
        profile.ModifiedAtUtc = DateTimeOffset.UtcNow;

        await using var conn = _db.CreateConnection();
        await SqliteDatabaseInitializer.InsertCrosshairAsync(conn, profile, cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var conn = _db.CreateConnection();
        await using var cmd = new SqliteCommand("DELETE FROM CrosshairProfiles WHERE Id = @Id;", conn);
        cmd.Parameters.AddWithValue("@Id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string> ExportJsonAsync(IEnumerable<string>? profileIds = null, CancellationToken cancellationToken = default)
    {
        var all = await GetAllAsync(cancellationToken);
        var idSet = profileIds?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = idSet is null
            ? all.ToList()
            : all.Where(p => idSet.Contains(p.Id)).ToList();

        var export = new CrosshairLibraryExport
        {
            SchemaVersion = 1,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            ApplicationVersion = "1.0.0",
            Profiles = selected
        };

        return JsonSerializer.Serialize(export, BackupJsonOptions);
    }

    public async Task<IReadOnlyList<CrosshairProfile>> ImportJsonAsync(string jsonContent, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jsonContent))
        {
            throw new InvalidDataException("JSON backup content is empty.");
        }

        List<CrosshairProfile>? incomingProfiles = null;

        var export = JsonSerializer.Deserialize<CrosshairLibraryExport>(jsonContent, BackupJsonOptions);
        if (export?.Profiles is { Count: > 0 })
        {
            incomingProfiles = export.Profiles;
        }
        else
        {
            // Also support single profile JSON
            var single = JsonSerializer.Deserialize<CrosshairProfile>(jsonContent, BackupJsonOptions);
            if (single is not null && !string.IsNullOrWhiteSpace(single.Name))
            {
                incomingProfiles = [single];
            }
        }

        if (incomingProfiles is null || incomingProfiles.Count == 0)
        {
            throw new InvalidDataException("No valid crosshair profiles found in JSON file.");
        }

        var existingIds = (await GetAllAsync(cancellationToken)).Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var imported = new List<CrosshairProfile>(incomingProfiles.Count);

        foreach (var raw in incomingProfiles)
        {
            var item = raw.Clone(newId: string.IsNullOrWhiteSpace(raw.Id) || existingIds.Contains(raw.Id));
            item.Name = string.IsNullOrWhiteSpace(item.Name) ? "Imported Crosshair" : item.Name.Trim();
            item.Category = string.IsNullOrWhiteSpace(item.Category) ? "Imported" : item.Category.Trim();
            item.ModifiedAtUtc = DateTimeOffset.UtcNow;
            await SaveAsync(item, cancellationToken);
            existingIds.Add(item.Id);
            imported.Add(item);
        }

        return imported;
    }

    private static CrosshairProfile ReadProfile(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        Category = r.GetString(2),
        IsFavorite = r.GetInt32(3) != 0,
        Source = (CrosshairSource)r.GetInt32(4),
        OriginalValorantCode = r.IsDBNull(5) ? null : r.GetString(5),
        AssociatedGameExe = r.IsDBNull(6) ? null : r.GetString(6),
        CreatedAtUtc = DateTimeOffset.TryParse(r.GetString(7), out var c) ? c : DateTimeOffset.UtcNow,
        ModifiedAtUtc = DateTimeOffset.TryParse(r.GetString(8), out var m) ? m : DateTimeOffset.UtcNow,
        Settings = SqliteDatabaseInitializer.DeserializeSettings(r.GetString(9))
    };
}
