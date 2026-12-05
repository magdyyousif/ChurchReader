using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Data;

public sealed record VariableWithOptions(
    LiturgicalVariableRecord Variable,
    IReadOnlyList<LiturgicalVariableOptionRecord> Options);

public sealed class LiturgicalVariableRepository(ISqliteConnectionFactory connectionFactory)
{
    public async Task<IReadOnlyList<VariableWithOptions>> GetAllVariablesAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();

        var optionsByKey = new Dictionary<string, List<LiturgicalVariableOptionRecord>>(StringComparer.Ordinal);
        await using (var optCmd = conn.CreateCommand())
        {
            optCmd.CommandText = """
                SELECT Id, VariableKey, Priority, LiturgicalRuleJson, ValueEn, ValueCop, ValueAr
                FROM LiturgicalVariableOption
                ORDER BY VariableKey ASC, Priority DESC, Id ASC;
                """;
            await using var r = await optCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var key = r.GetString(1);
                if (!optionsByKey.TryGetValue(key, out var list))
                {
                    list = [];
                    optionsByKey[key] = list;
                }
                list.Add(new LiturgicalVariableOptionRecord(
                    Id: r.GetString(0),
                    VariableKey: key,
                    Priority: r.GetInt32(2),
                    LiturgicalRuleJson: r.IsDBNull(3) ? null : r.GetString(3),
                    ValueEn: r.IsDBNull(4) ? null : r.GetString(4),
                    ValueCop: r.IsDBNull(5) ? null : r.GetString(5),
                    ValueAr: r.IsDBNull(6) ? null : r.GetString(6)));
            }
        }

        var result = new List<VariableWithOptions>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Key, Description, Category FROM LiturgicalVariable ORDER BY Key ASC;";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var key = r.GetString(0);
                var variable = new LiturgicalVariableRecord(
                    Key: key,
                    Description: r.IsDBNull(1) ? null : r.GetString(1),
                    Category: r.GetString(2));
                result.Add(new VariableWithOptions(variable, optionsByKey.GetValueOrDefault(key, [])));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<ChurchProfileEntry>> GetChurchProfileAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Key, ValueEn, ValueCop, ValueAr FROM ChurchProfile ORDER BY Key ASC;";

        var entries = new List<ChurchProfileEntry>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            entries.Add(new ChurchProfileEntry(
                Key: r.GetString(0),
                ValueEn: r.IsDBNull(1) ? null : r.GetString(1),
                ValueCop: r.IsDBNull(2) ? null : r.GetString(2),
                ValueAr: r.IsDBNull(3) ? null : r.GetString(3)));
        }
        return entries;
    }

    public async Task UpsertChurchProfileEntryAsync(ChurchProfileEntry entry, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ChurchProfile (Key, ValueEn, ValueCop, ValueAr)
            VALUES ($key, $en, $cop, $ar)
            ON CONFLICT(Key) DO UPDATE SET
                ValueEn = excluded.ValueEn,
                ValueCop = excluded.ValueCop,
                ValueAr = excluded.ValueAr;
            """;
        cmd.Parameters.AddWithValue("$key", entry.Key);
        cmd.Parameters.AddWithValue("$en", (object?)entry.ValueEn ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cop", (object?)entry.ValueCop ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ar", (object?)entry.ValueAr ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdateVariableOptionAsync(LiturgicalVariableOptionRecord opt, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE LiturgicalVariableOption
            SET Priority = $priority,
                LiturgicalRuleJson = $rule,
                ValueEn = $en,
                ValueCop = $cop,
                ValueAr = $ar
            WHERE Id = $id AND VariableKey = $varKey;
            """;
        cmd.Parameters.AddWithValue("$id", opt.Id);
        cmd.Parameters.AddWithValue("$varKey", opt.VariableKey);
        cmd.Parameters.AddWithValue("$priority", opt.Priority);
        cmd.Parameters.AddWithValue("$rule", (object?)opt.LiturgicalRuleJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$en", (object?)opt.ValueEn ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cop", (object?)opt.ValueCop ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ar", (object?)opt.ValueAr ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
