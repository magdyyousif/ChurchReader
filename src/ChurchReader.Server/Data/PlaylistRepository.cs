using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data.Models;
using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data;

public sealed record PlaylistSummary(
    string Id,
    string Name,
    string? Description,
    string CreatedAt,
    int ItemCount,
    int ActiveItemCount);

public sealed record PlaylistItemDetail(
    string Id,
    string PlaylistId,
    string SectionId,
    string BookId,
    string BookTitleEn,
    string SectionTitleEn,
    string? SectionTitleAr,
    int SortOrder,
    bool IsSkipped,
    int ChunkCount,
    string? FirstChunkId);

public sealed record PlaylistWithItems(
    PlaylistRecord Playlist,
    IReadOnlyList<PlaylistItemDetail> Items);

public sealed record UpsertPlaylistItemInput(
    string SectionId,
    bool IsSkipped);

public sealed record UpsertPlaylistRequest(
    string? Id,
    string Name,
    string? Description,
    IReadOnlyList<UpsertPlaylistItemInput> Items);

public sealed record PlaylistChunkRef(
    string Id,
    string SectionId,
    string? ParentSectionId,
    string? SectionSlotKey,
    string? SectionLiturgicalRuleJson,
    string? ChunkLiturgicalRuleJson,
    bool IsInaudible,
    bool IsInstructionOnly,
    string SectionTitleEn = "",
    bool SectionIsSkipped = false);

public sealed class PlaylistRepository(ISqliteConnectionFactory connectionFactory)
{
    public async Task<IReadOnlyList<PlaylistSummary>> GetPlaylistsAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.Id, p.Name, p.Description, p.CreatedAt,
                   COUNT(i.Id) AS ItemCount,
                   SUM(CASE WHEN i.Id IS NOT NULL AND i.IsSkipped = 0 THEN 1 ELSE 0 END) AS ActiveCount
            FROM Playlist p
            LEFT JOIN PlaylistItem i ON i.PlaylistId = p.Id
            GROUP BY p.Id, p.Name, p.Description, p.CreatedAt
            ORDER BY p.CreatedAt DESC, p.Name ASC;
            """;

        var results = new List<PlaylistSummary>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            results.Add(new PlaylistSummary(
                Id: r.GetString(0),
                Name: r.GetString(1),
                Description: r.IsDBNull(2) ? null : r.GetString(2),
                CreatedAt: r.GetString(3),
                ItemCount: r.GetInt32(4),
                ActiveItemCount: r.IsDBNull(5) ? 0 : r.GetInt32(5)));
        }
        return results;
    }

    public async Task<PlaylistWithItems?> GetPlaylistWithItemsAsync(string playlistId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();

        PlaylistRecord? playlist = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, Name, Description, CreatedAt FROM Playlist WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", playlistId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                playlist = new PlaylistRecord(
                    Id: r.GetString(0),
                    Name: r.GetString(1),
                    Description: r.IsDBNull(2) ? null : r.GetString(2),
                    CreatedAt: r.GetString(3));
            }
        }

        if (playlist is null) return null;

        var items = new List<PlaylistItemDetail>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT i.Id, i.PlaylistId, i.SectionId, b.Id, b.TitleEn,
                       s.TitleEn, s.TitleAr, i.SortOrder, i.IsSkipped,
                       (SELECT COUNT(*) FROM Chunk c WHERE c.SectionId = s.Id) AS ChunkCount,
                       (SELECT c.Id FROM Chunk c WHERE c.SectionId = s.Id ORDER BY c.CanonicalOrder ASC, c.Id ASC LIMIT 1) AS FirstChunkId
                FROM PlaylistItem i
                INNER JOIN Section s ON s.Id = i.SectionId
                INNER JOIN Book b ON b.Id = s.BookId
                WHERE i.PlaylistId = $playlistId
                ORDER BY i.SortOrder ASC, i.Id ASC;
                """;
            cmd.Parameters.AddWithValue("$playlistId", playlistId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                items.Add(new PlaylistItemDetail(
                    Id: r.GetString(0),
                    PlaylistId: r.GetString(1),
                    SectionId: r.GetString(2),
                    BookId: r.GetString(3),
                    BookTitleEn: r.GetString(4),
                    SectionTitleEn: r.GetString(5),
                    SectionTitleAr: r.IsDBNull(6) ? null : r.GetString(6),
                    SortOrder: r.GetInt32(7),
                    IsSkipped: r.GetInt32(8) != 0,
                    ChunkCount: r.GetInt32(9),
                    FirstChunkId: r.IsDBNull(10) ? null : r.GetString(10)));
            }
        }

        return new PlaylistWithItems(playlist, items);
    }

    public async Task<PlaylistWithItems> UpsertPlaylistAsync(UpsertPlaylistRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new ArgumentException("Playlist name is required.");
        }

        var id = string.IsNullOrWhiteSpace(request.Id)
            ? $"pl-{Guid.NewGuid():N}"[..15]
            : request.Id.Trim();
        var now = DateTime.UtcNow.ToString("O");

        await using var conn = connectionFactory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Playlist (Id, Name, Description, CreatedAt)
                VALUES ($id, $name, $desc, $createdAt)
                ON CONFLICT(Id) DO UPDATE SET
                    Name = excluded.Name,
                    Description = excluded.Description;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$name", request.Name.Trim());
            cmd.Parameters.AddWithValue("$desc", string.IsNullOrWhiteSpace(request.Description) ? DBNull.Value : request.Description.Trim());
            cmd.Parameters.AddWithValue("$createdAt", now);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM PlaylistItem WHERE PlaylistId = $playlistId;";
            del.Parameters.AddWithValue("$playlistId", id);
            await del.ExecuteNonQueryAsync(ct);
        }

        var sort = 10;
        foreach (var item in request.Items)
        {
            await using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO PlaylistItem (Id, PlaylistId, SectionId, SortOrder, IsSkipped)
                VALUES ($id, $playlistId, $sectionId, $sortOrder, $isSkipped);
                """;
            ins.Parameters.AddWithValue("$id", $"{id}-{sort:D4}");
            ins.Parameters.AddWithValue("$playlistId", id);
            ins.Parameters.AddWithValue("$sectionId", item.SectionId);
            ins.Parameters.AddWithValue("$sortOrder", sort);
            ins.Parameters.AddWithValue("$isSkipped", item.IsSkipped ? 1 : 0);
            await ins.ExecuteNonQueryAsync(ct);
            sort += 10;
        }

        await tx.CommitAsync(ct);
        return (await GetPlaylistWithItemsAsync(id, ct))!;
    }

    public async Task<bool> DeletePlaylistAsync(string playlistId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Playlist WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", playlistId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<IReadOnlyList<string>> GetOrderedChunkIdsAsync(string playlistId, CancellationToken ct = default)
    {
        var refs = await GetOrderedChunkRefsAsync(playlistId, ct);
        return refs.Select(r => r.Id).ToList();
    }

    public async Task<IReadOnlyList<PlaylistChunkRef>> GetOrderedChunkRefsAsync(
        string playlistId,
        CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.Id, c.SectionId, s.ParentSectionId, s.SlotKey,
                   s.LiturgicalRuleJson, c.LiturgicalRuleJson,
                   c.IsInaudible, c.BlocksJson, s.TitleEn, s.IsSkipped
            FROM PlaylistItem i
            INNER JOIN Section s ON s.Id = i.SectionId
            INNER JOIN Chunk c ON c.SectionId = i.SectionId
            WHERE i.PlaylistId = $playlistId
              AND i.IsSkipped = 0
            ORDER BY i.SortOrder ASC, c.CanonicalOrder ASC, c.Id ASC;
            """;
        cmd.Parameters.AddWithValue("$playlistId", playlistId);

        var items = new List<PlaylistChunkRef>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var blocksJson = r.IsDBNull(7) ? null : r.GetString(7);
            items.Add(new PlaylistChunkRef(
                Id: r.GetString(0),
                SectionId: r.GetString(1),
                ParentSectionId: r.IsDBNull(2) ? null : r.GetString(2),
                SectionSlotKey: r.IsDBNull(3) ? null : r.GetString(3),
                SectionLiturgicalRuleJson: r.IsDBNull(4) ? null : r.GetString(4),
                ChunkLiturgicalRuleJson: r.IsDBNull(5) ? null : r.GetString(5),
                IsInaudible: r.GetInt32(6) != 0,
                IsInstructionOnly: TocService.IsInstructionOnlyBlocksJson(blocksJson),
                SectionTitleEn: r.GetString(8),
                SectionIsSkipped: r.GetInt32(9) != 0));
        }
        return items;
    }
}
