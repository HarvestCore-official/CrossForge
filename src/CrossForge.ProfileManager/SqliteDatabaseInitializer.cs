using CrossForge.Core.Models;
using CrossForge.CrosshairEngine;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace CrossForge.ProfileManager;

/// <summary>
/// Manages SQLite schema creation and first-run starter crosshair seeding.
/// </summary>
public sealed class SqliteDatabaseInitializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public string DatabasePath { get; }

    public SqliteDatabaseInitializer(string? databasePath = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CrossForge");
            Directory.CreateDirectory(appData);
            DatabasePath = Path.Combine(appData, "crossforge.db");
        }
        else
        {
            var dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            DatabasePath = databasePath;
        }
    }

    public SqliteConnection CreateConnection()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        var conn = new SqliteConnection(cs);
        conn.Open();
        return conn;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = CreateConnection();

        const string ddl = """
            CREATE TABLE IF NOT EXISTS CrosshairProfiles (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Category TEXT NOT NULL,
                IsFavorite INTEGER NOT NULL,
                Source INTEGER NOT NULL,
                OriginalValorantCode TEXT NULL,
                AssociatedGameExe TEXT NULL,
                CreatedAtUtc TEXT NOT NULL,
                ModifiedAtUtc TEXT NOT NULL,
                SettingsJson TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS GameProfiles (
                Id TEXT PRIMARY KEY,
                GameName TEXT NOT NULL,
                ExecutableName TEXT NOT NULL,
                ExecutableFullPath TEXT NULL,
                CrosshairProfileId TEXT NULL,
                AutoSwitchEnabled INTEGER NOT NULL,
                OverlayEnabled INTEGER NOT NULL,
                UseCustomPosition INTEGER NOT NULL,
                OffsetX INTEGER NOT NULL,
                OffsetY INTEGER NOT NULL,
                PreferredMonitorDeviceName TEXT NULL,
                AnchorMode INTEGER NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                ModifiedAtUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_GameProfiles_Exe ON GameProfiles (ExecutableName);
            """;

        await using (var cmd = new SqliteCommand(ddl, conn))
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var countCmd = new SqliteCommand("SELECT COUNT(1) FROM CrosshairProfiles;", conn);
        var count = Convert.ToInt32(await countCmd.ExecuteScalarAsync(cancellationToken));
        if (count == 0)
        {
            foreach (var starter in CrosshairPresets.CreateStarterProfiles())
            {
                await InsertCrosshairAsync(conn, starter, cancellationToken);
            }
        }
    }

    internal static async Task InsertCrosshairAsync(SqliteConnection conn, CrosshairProfile p, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO CrosshairProfiles
                (Id, Name, Category, IsFavorite, Source, OriginalValorantCode, AssociatedGameExe, CreatedAtUtc, ModifiedAtUtc, SettingsJson)
            VALUES
                (@Id, @Name, @Category, @IsFavorite, @Source, @OriginalValorantCode, @AssociatedGameExe, @CreatedAtUtc, @ModifiedAtUtc, @SettingsJson)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                Category = excluded.Category,
                IsFavorite = excluded.IsFavorite,
                Source = excluded.Source,
                OriginalValorantCode = excluded.OriginalValorantCode,
                AssociatedGameExe = excluded.AssociatedGameExe,
                ModifiedAtUtc = excluded.ModifiedAtUtc,
                SettingsJson = excluded.SettingsJson;
            """;

        await using var cmd = new SqliteCommand(sql, conn);
        cmd.Parameters.AddWithValue("@Id", p.Id);
        cmd.Parameters.AddWithValue("@Name", p.Name);
        cmd.Parameters.AddWithValue("@Category", p.Category);
        cmd.Parameters.AddWithValue("@IsFavorite", p.IsFavorite ? 1 : 0);
        cmd.Parameters.AddWithValue("@Source", (int)p.Source);
        cmd.Parameters.AddWithValue("@OriginalValorantCode", (object?)p.OriginalValorantCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AssociatedGameExe", (object?)p.AssociatedGameExe ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@CreatedAtUtc", p.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@ModifiedAtUtc", p.ModifiedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@SettingsJson", JsonSerializer.Serialize(p.Settings, JsonOptions));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static CrosshairModel DeserializeSettings(string json) =>
        JsonSerializer.Deserialize<CrosshairModel>(json, JsonOptions) ?? new CrosshairModel();
}
