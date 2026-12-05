using System.Text;
using System.Text.Json;
using ChurchReader.Server.Data.Models;
using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data.Search;

public sealed record SearchHit(
    string ChunkId,
    string BookId,
    string BookTitleEn,
    string? BookTitleAr,
    string SectionId,
    string SectionTitleEn,
    string? SectionTitleAr,
    string? ChunkLabel,
    string SpeakerRole,
    string Snippet);

public sealed class SearchRepository(ISqliteConnectionFactory connectionFactory)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task IndexChunkAsync(string chunkId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await IndexChunkInternalAsync(conn, tx, chunkId, ct);
        await tx.CommitAsync(ct);
    }

    public async Task RemoveChunkAsync(string chunkId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ChunkSearchFts WHERE ChunkId = $chunkId;";
        cmd.Parameters.AddWithValue("$chunkId", chunkId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RebuildIndexAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        await using (var clear = conn.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM ChunkSearchFts;";
            await clear.ExecuteNonQueryAsync(ct);
        }

        var rows = new List<(string ChunkId, string BookId, string SectionId, string BookTitle, string SectionTitle, string BlocksJson)>();
        await using (var select = conn.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = """
                SELECT c.Id, b.Id, s.Id,
                       COALESCE(b.TitleEn, '') || ' ' || COALESCE(b.TitleAr, '') || ' ' || COALESCE(b.TitleCop, ''),
                       COALESCE(s.TitleEn, '') || ' ' || COALESCE(s.TitleAr, '') || ' ' || COALESCE(s.TitleCop, ''),
                       c.BlocksJson
                FROM Chunk c
                INNER JOIN Section s ON s.Id = c.SectionId
                INNER JOIN Book b ON b.Id = s.BookId;
                """;
            await using var reader = await select.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5)));
            }
        }

        await using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO ChunkSearchFts (
                ChunkId, BookId, SectionId, BookTitle, SectionTitle, TextEn, TextArNormalized, TextCop
            ) VALUES (
                $chunkId, $bookId, $sectionId, $bookTitle, $sectionTitle, $textEn, $textAr, $textCop
            );
            """;
        var pChunkId = insert.Parameters.Add("$chunkId", SqliteType.Text);
        var pBookId = insert.Parameters.Add("$bookId", SqliteType.Text);
        var pSectionId = insert.Parameters.Add("$sectionId", SqliteType.Text);
        var pBookTitle = insert.Parameters.Add("$bookTitle", SqliteType.Text);
        var pSectionTitle = insert.Parameters.Add("$sectionTitle", SqliteType.Text);
        var pTextEn = insert.Parameters.Add("$textEn", SqliteType.Text);
        var pTextAr = insert.Parameters.Add("$textAr", SqliteType.Text);
        var pTextCop = insert.Parameters.Add("$textCop", SqliteType.Text);

        foreach (var row in rows)
        {
            var (textEn, textAr, textCop) = FlattenBlocks(row.BlocksJson);
            pChunkId.Value = row.ChunkId;
            pBookId.Value = row.BookId;
            pSectionId.Value = row.SectionId;
            pBookTitle.Value = ArabicTextNormalizer.Normalize(row.BookTitle);
            pSectionTitle.Value = ArabicTextNormalizer.Normalize(row.SectionTitle);
            pTextEn.Value = textEn;
            pTextAr.Value = textAr;
            pTextCop.Value = textCop;
            await insert.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        string query,
        string? bookId = null,
        int limit = 25,
        CancellationToken ct = default)
    {
        var ftsQuery = BuildSafeFtsQuery(query);
        if (string.IsNullOrEmpty(ftsQuery))
        {
            return [];
        }

        limit = Math.Clamp(limit, 1, 100);

        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                f.ChunkId,
                b.Id,
                b.TitleEn,
                b.TitleAr,
                s.Id,
                s.TitleEn,
                s.TitleAr,
                c.Label,
                c.SpeakerRole,
                snippet(ChunkSearchFts, -1, '<mark>', '</mark>', '…', 18) AS Snippet
            FROM ChunkSearchFts f
            INNER JOIN Chunk c ON c.Id = f.ChunkId
            INNER JOIN Section s ON s.Id = f.SectionId
            INNER JOIN Book b ON b.Id = f.BookId
            WHERE ChunkSearchFts MATCH $query
              AND ($bookId IS NULL OR f.BookId = $bookId)
            ORDER BY bm25(ChunkSearchFts, 0.0, 0.0, 0.0, 2.0, 3.0, 1.0, 1.0, 1.0) ASC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$query", ftsQuery);
        cmd.Parameters.AddWithValue("$bookId", string.IsNullOrWhiteSpace(bookId) ? DBNull.Value : bookId);
        cmd.Parameters.AddWithValue("$limit", limit);

        var hits = new List<SearchHit>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            hits.Add(new SearchHit(
                ChunkId: reader.GetString(0),
                BookId: reader.GetString(1),
                BookTitleEn: reader.GetString(2),
                BookTitleAr: reader.IsDBNull(3) ? null : reader.GetString(3),
                SectionId: reader.GetString(4),
                SectionTitleEn: reader.GetString(5),
                SectionTitleAr: reader.IsDBNull(6) ? null : reader.GetString(6),
                ChunkLabel: reader.IsDBNull(7) ? null : reader.GetString(7),
                SpeakerRole: reader.GetString(8),
                Snippet: reader.IsDBNull(9) ? string.Empty : reader.GetString(9)));
        }

        return hits;
    }

    internal static async Task IndexChunkInternalAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string chunkId,
        CancellationToken ct)
    {
        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM ChunkSearchFts WHERE ChunkId = $chunkId;";
            del.Parameters.AddWithValue("$chunkId", chunkId);
            await del.ExecuteNonQueryAsync(ct);
        }

        await using var select = conn.CreateCommand();
        select.Transaction = tx;
        select.CommandText = """
            SELECT c.Id, b.Id, s.Id,
                   COALESCE(b.TitleEn, '') || ' ' || COALESCE(b.TitleAr, '') || ' ' || COALESCE(b.TitleCop, ''),
                   COALESCE(s.TitleEn, '') || ' ' || COALESCE(s.TitleAr, '') || ' ' || COALESCE(s.TitleCop, ''),
                   c.BlocksJson
            FROM Chunk c
            INNER JOIN Section s ON s.Id = c.SectionId
            INNER JOIN Book b ON b.Id = s.BookId
            WHERE c.Id = $chunkId;
            """;
        select.Parameters.AddWithValue("$chunkId", chunkId);

        await using var reader = await select.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return;
        }

        var bookId = reader.GetString(1);
        var sectionId = reader.GetString(2);
        var bookTitle = ArabicTextNormalizer.Normalize(reader.GetString(3));
        var sectionTitle = ArabicTextNormalizer.Normalize(reader.GetString(4));
        var blocksJson = reader.GetString(5);
        await reader.CloseAsync();

        var (textEn, textAr, textCop) = FlattenBlocks(blocksJson);

        await using var ins = conn.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = """
            INSERT INTO ChunkSearchFts (
                ChunkId, BookId, SectionId, BookTitle, SectionTitle, TextEn, TextArNormalized, TextCop
            ) VALUES (
                $chunkId, $bookId, $sectionId, $bookTitle, $sectionTitle, $textEn, $textAr, $textCop
            );
            """;
        ins.Parameters.AddWithValue("$chunkId", chunkId);
        ins.Parameters.AddWithValue("$bookId", bookId);
        ins.Parameters.AddWithValue("$sectionId", sectionId);
        ins.Parameters.AddWithValue("$bookTitle", bookTitle);
        ins.Parameters.AddWithValue("$sectionTitle", sectionTitle);
        ins.Parameters.AddWithValue("$textEn", textEn);
        ins.Parameters.AddWithValue("$textAr", textAr);
        ins.Parameters.AddWithValue("$textCop", textCop);
        await ins.ExecuteNonQueryAsync(ct);
    }

    internal static (string TextEn, string TextArNormalized, string TextCop) FlattenBlocks(string blocksJson)
    {
        if (string.IsNullOrWhiteSpace(blocksJson))
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        List<ChunkBlock>? blocks;
        try
        {
            blocks = JsonSerializer.Deserialize<List<ChunkBlock>>(blocksJson, JsonOptions);
        }
        catch (JsonException)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        if (blocks is null || blocks.Count == 0)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        var en = new StringBuilder();
        var ar = new StringBuilder();
        var cop = new StringBuilder();

        foreach (var b in blocks)
        {
            if (!string.IsNullOrWhiteSpace(b.En))
            {
                if (en.Length > 0) en.Append(' ');
                en.Append(b.En);
            }
            if (!string.IsNullOrWhiteSpace(b.Ar))
            {
                if (ar.Length > 0) ar.Append(' ');
                ar.Append(ArabicTextNormalizer.Normalize(b.Ar));
            }
            if (!string.IsNullOrWhiteSpace(b.Cop))
            {
                if (cop.Length > 0) cop.Append(' ');
                cop.Append(b.Cop);
            }
            if (!string.IsNullOrWhiteSpace(b.El))
            {
                if (cop.Length > 0) cop.Append(' ');
                cop.Append(b.El);
            }
        }

        return (en.ToString(), ar.ToString(), cop.ToString());
    }

    internal static string BuildSafeFtsQuery(string? rawQuery)
    {
        var normalized = ArabicTextNormalizer.Normalize(rawQuery);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        var tokens = new List<string>();
        var current = new StringBuilder();

        foreach (var ch in normalized)
        {
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(ch);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        // Prefix match each sanitized token so live type-ahead works cleanly
        return string.Join(" AND ", tokens.Select(t => $"\"{t}\"*"));
    }
}
