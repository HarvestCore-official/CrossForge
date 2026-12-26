using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using Microsoft.Data.Sqlite;

namespace CrossForge.ProfileManager;

public sealed class SqliteGameProfileRepository : IGameProfileRepository
{
    private readonly SqliteDatabaseInitializer _db;

    public SqliteGameProfileRepository(SqliteDatabaseInitializer db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<GameProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _db.InitializeAsync(cancellationToken);
        await using var conn = _db.CreateConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, GameName, ExecutableName, ExecutableFullPath, CrosshairProfileId, AutoSwitchEnabled, OverlayEnabled, UseCustomPosition, OffsetX, OffsetY, PreferredMonitorDeviceName, AnchorMode, CreatedAtUtc, ModifiedAtUtc FROM GameProfiles ORDER BY GameName ASC;",
            conn);

        var list = new List<GameProfile>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadGameProfile(reader));
        }

        return list;
    }

    public async Task<GameProfile?> GetByExecutableAsync(string executableName, CancellationToken cancellationToken = default)
    {
        await _db.InitializeAsync(cancellationToken);
        await using var conn = _db.CreateConnection();
        await using var cmd = new SqliteCommand(
            "SELECT Id, GameName, ExecutableName, ExecutableFullPath, CrosshairProfileId, AutoSwitchEnabled, OverlayEnabled, UseCustomPosition, OffsetX, OffsetY, PreferredMonitorDeviceName, AnchorMode, CreatedAtUtc, ModifiedAtUtc FROM GameProfiles WHERE LOWER(ExecutableName) = LOWER(@Exe) LIMIT 1;",
            conn);
        cmd.Parameters.AddWithValue("@Exe", executableName.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadGameProfile(reader) : null;
    }

    public async Task SaveAsync(GameProfile gameProfile, CancellationToken cancellationToken = default)
    {
        await _db.InitializeAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(gameProfile.Id))
        {
            gameProfile.Id = Guid.NewGuid().ToString("N");
        }
        gameProfile.ModifiedAtUtc = DateTimeOffset.UtcNow;

        await using var conn = _db.CreateConnection();
        const string sql = """
            INSERT INTO GameProfiles
                (Id, GameName, ExecutableName, ExecutableFullPath, CrosshairProfileId, AutoSwitchEnabled, OverlayEnabled, UseCustomPosition, OffsetX, OffsetY, PreferredMonitorDeviceName, AnchorMode, CreatedAtUtc, ModifiedAtUtc)
            VALUES
                (@Id, @GameName, @ExecutableName, @ExecutableFullPath, @CrosshairProfileId, @AutoSwitchEnabled, @OverlayEnabled, @UseCustomPosition, @OffsetX, @OffsetY, @PreferredMonitorDeviceName, @AnchorMode, @CreatedAtUtc, @ModifiedAtUtc)
            ON CONFLICT(Id) DO UPDATE SET
                GameName = excluded.GameName,
                ExecutableName = excluded.ExecutableName,
                ExecutableFullPath = excluded.ExecutableFullPath,
                CrosshairProfileId = excluded.CrosshairProfileId,
                AutoSwitchEnabled = excluded.AutoSwitchEnabled,
                OverlayEnabled = excluded.OverlayEnabled,
                UseCustomPosition = excluded.UseCustomPosition,
                OffsetX = excluded.OffsetX,
                OffsetY = excluded.OffsetY,
                PreferredMonitorDeviceName = excluded.PreferredMonitorDeviceName,
                AnchorMode = excluded.AnchorMode,
                ModifiedAtUtc = excluded.ModifiedAtUtc;
            """;

        await using var cmd = new SqliteCommand(sql, conn);
        cmd.Parameters.AddWithValue("@Id", gameProfile.Id);
        cmd.Parameters.AddWithValue("@GameName", gameProfile.GameName.Trim());
        cmd.Parameters.AddWithValue("@ExecutableName", gameProfile.ExecutableName.Trim());
        cmd.Parameters.AddWithValue("@ExecutableFullPath", (object?)gameProfile.ExecutableFullPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@CrosshairProfileId", (object?)gameProfile.CrosshairProfileId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AutoSwitchEnabled", gameProfile.AutoSwitchEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@OverlayEnabled", gameProfile.OverlayEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@UseCustomPosition", gameProfile.UseCustomPosition ? 1 : 0);
        cmd.Parameters.AddWithValue("@OffsetX", gameProfile.OffsetX);
        cmd.Parameters.AddWithValue("@OffsetY", gameProfile.OffsetY);
        cmd.Parameters.AddWithValue("@PreferredMonitorDeviceName", (object?)gameProfile.PreferredMonitorDeviceName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AnchorMode", (int)gameProfile.AnchorMode);
        cmd.Parameters.AddWithValue("@CreatedAtUtc", gameProfile.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@ModifiedAtUtc", gameProfile.ModifiedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await _db.InitializeAsync(cancellationToken);
        await using var conn = _db.CreateConnection();
        await using var cmd = new SqliteCommand("DELETE FROM GameProfiles WHERE Id = @Id;", conn);
        cmd.Parameters.AddWithValue("@Id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static GameProfile ReadGameProfile(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        GameName = r.GetString(1),
        ExecutableName = r.GetString(2),
        ExecutableFullPath = r.IsDBNull(3) ? null : r.GetString(3),
        CrosshairProfileId = r.IsDBNull(4) ? null : r.GetString(4),
        AutoSwitchEnabled = r.GetInt32(5) != 0,
        OverlayEnabled = r.GetInt32(6) != 0,
        UseCustomPosition = r.GetInt32(7) != 0,
        OffsetX = r.GetInt32(8),
        OffsetY = r.GetInt32(9),
        PreferredMonitorDeviceName = r.IsDBNull(10) ? null : r.GetString(10),
        AnchorMode = (OverlayAnchorMode)r.GetInt32(11),
        CreatedAtUtc = DateTimeOffset.TryParse(r.GetString(12), out var c) ? c : DateTimeOffset.UtcNow,
        ModifiedAtUtc = DateTimeOffset.TryParse(r.GetString(13), out var m) ? m : DateTimeOffset.UtcNow
    };
}
