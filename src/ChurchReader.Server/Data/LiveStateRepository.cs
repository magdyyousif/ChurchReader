using ChurchReader.Server.Data.Models;
using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data;

public sealed class LiveStateRepository(ISqliteConnectionFactory connectionFactory)
{
    public async Task<LiveStateRecord> GetAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        return await ReadCurrentAsync(conn, null, ct);
    }

    public async Task<LiveStateRecord> UpdateAsync(
        Func<LiveStateRecord, LiveStateRecord> mutator,
        CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        var current = await ReadCurrentAsync(conn, tx, ct);
        var mutated = mutator(current);
        var next = mutated with
        {
            Revision = current.Revision + 1,
            UpdatedAt = DateTime.UtcNow.ToString("O")
        };

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE LiveState SET
                ActiveChunkId = $activeChunkId,
                ActivePlaylistId = $activePlaylistId,
                Mode = $mode,
                Theme = $theme,
                CopticDateOverride = $copticDateOverride,
                UseVespersNextDay = $useVespersNextDay,
                VariableOverridesJson = $variableOverridesJson,
                ActiveControllerId = $activeControllerId,
                ActiveControllerName = $activeControllerName,
                Revision = $revision,
                UpdatedAt = $updatedAt,
                ShowSilentPrayers = $showSilentPrayers,
                ShowInstructions = $showInstructions,
                SeasonOverride = $seasonOverride,
                DayOfWeekOverride = $dayOfWeekOverride,
                ActiveWindowJson = $activeWindowJson
            WHERE SingletonId = 1;
            """;
        cmd.Parameters.AddWithValue("$activeChunkId", (object?)next.ActiveChunkId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$activePlaylistId", (object?)next.ActivePlaylistId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mode", next.Mode);
        cmd.Parameters.AddWithValue("$theme", next.Theme);
        cmd.Parameters.AddWithValue("$copticDateOverride", (object?)next.CopticDateOverride ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$useVespersNextDay", next.UseVespersNextDay ? 1 : 0);
        cmd.Parameters.AddWithValue("$variableOverridesJson", (object?)next.VariableOverridesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$activeControllerId", (object?)next.ActiveControllerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$activeControllerName", (object?)next.ActiveControllerName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$revision", next.Revision);
        cmd.Parameters.AddWithValue("$updatedAt", next.UpdatedAt);
        cmd.Parameters.AddWithValue("$showSilentPrayers", next.ShowSilentPrayers ? 1 : 0);
        cmd.Parameters.AddWithValue("$showInstructions", next.ShowInstructions ? 1 : 0);
        cmd.Parameters.AddWithValue("$seasonOverride", (object?)next.SeasonOverride ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dayOfWeekOverride", (object?)next.DayOfWeekOverride ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$activeWindowJson", (object?)next.ActiveWindowJson ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);

        await tx.CommitAsync(ct);
        return next;
    }

    private static async Task<LiveStateRecord> ReadCurrentAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT ActiveChunkId, ActivePlaylistId, Mode, Theme, CopticDateOverride,
                   UseVespersNextDay, VariableOverridesJson, ActiveControllerId,
                   ActiveControllerName, Revision, UpdatedAt, ShowSilentPrayers, ShowInstructions,
                   SeasonOverride, DayOfWeekOverride, ActiveWindowJson
            FROM LiveState
            WHERE SingletonId = 1;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            throw new InvalidOperationException("LiveState singleton row is missing. Ensure migrations have been applied.");
        }

        return new LiveStateRecord(
            ActiveChunkId: reader.IsDBNull(0) ? null : reader.GetString(0),
            ActivePlaylistId: reader.IsDBNull(1) ? null : reader.GetString(1),
            Mode: reader.GetString(2),
            Theme: reader.GetString(3),
            CopticDateOverride: reader.IsDBNull(4) ? null : reader.GetString(4),
            UseVespersNextDay: reader.GetInt32(5) != 0,
            VariableOverridesJson: reader.IsDBNull(6) ? null : reader.GetString(6),
            ActiveControllerId: reader.IsDBNull(7) ? null : reader.GetString(7),
            ActiveControllerName: reader.IsDBNull(8) ? null : reader.GetString(8),
            Revision: reader.GetInt32(9),
            UpdatedAt: reader.GetString(10),
            ShowSilentPrayers: reader.GetInt32(11) != 0,
            ShowInstructions: reader.GetInt32(12) != 0,
            SeasonOverride: reader.IsDBNull(13) ? null : reader.GetString(13),
            DayOfWeekOverride: reader.IsDBNull(14) ? null : reader.GetString(14),
            ActiveWindowJson: reader.IsDBNull(15) ? null : reader.GetString(15));
    }
}
