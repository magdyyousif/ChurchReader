using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Data.Search;
using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data;

public sealed class LibraryRepository(ISqliteConnectionFactory connectionFactory)
{
    public async Task UpsertBookAsync(BookRecord book, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Book (Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson)
            VALUES ($id, $titleEn, $titleAr, $titleCop, $bookType, $canonicalOrder, $defaultColumnsJson)
            ON CONFLICT(Id) DO UPDATE SET
                TitleEn = excluded.TitleEn,
                TitleAr = excluded.TitleAr,
                TitleCop = excluded.TitleCop,
                BookType = excluded.BookType,
                CanonicalOrder = excluded.CanonicalOrder,
                DefaultColumnsJson = excluded.DefaultColumnsJson;
            """;
        cmd.Parameters.AddWithValue("$id", book.Id);
        cmd.Parameters.AddWithValue("$titleEn", book.TitleEn);
        cmd.Parameters.AddWithValue("$titleAr", (object?)book.TitleAr ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$titleCop", (object?)book.TitleCop ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bookType", book.BookType);
        cmd.Parameters.AddWithValue("$canonicalOrder", book.CanonicalOrder);
        cmd.Parameters.AddWithValue("$defaultColumnsJson", book.DefaultColumnsJson);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<BookRecord>> GetBooksAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson
            FROM Book
            ORDER BY CanonicalOrder ASC, Id ASC;
            """;
        var results = new List<BookRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadBook(reader));
        }
        return results;
    }

    public async Task<BookRecord?> GetBookByIdAsync(string bookId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson
            FROM Book
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", bookId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadBook(reader) : null;
    }

    public async Task UpsertSectionAsync(SectionRecord section, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Section (
                Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange, IsSkipped,
                CommentaryEn, CommentaryAr
            )
            VALUES (
                $id, $bookId, $parentSectionId, $titleEn, $titleAr, $titleCop,
                $canonicalOrder, $slotKey, $liturgicalRuleJson, $isPinnedQuickJump, $sourcePageRange, $isSkipped,
                $commentaryEn, $commentaryAr
            )
            ON CONFLICT(Id) DO UPDATE SET
                BookId = excluded.BookId,
                ParentSectionId = excluded.ParentSectionId,
                TitleEn = excluded.TitleEn,
                TitleAr = excluded.TitleAr,
                TitleCop = excluded.TitleCop,
                CanonicalOrder = excluded.CanonicalOrder,
                SlotKey = excluded.SlotKey,
                LiturgicalRuleJson = excluded.LiturgicalRuleJson,
                IsPinnedQuickJump = excluded.IsPinnedQuickJump,
                SourcePageRange = excluded.SourcePageRange,
                CommentaryEn = COALESCE(excluded.CommentaryEn, Section.CommentaryEn),
                CommentaryAr = COALESCE(excluded.CommentaryAr, Section.CommentaryAr);
            """;
        cmd.Parameters.AddWithValue("$id", section.Id);
        cmd.Parameters.AddWithValue("$bookId", section.BookId);
        cmd.Parameters.AddWithValue("$parentSectionId", (object?)section.ParentSectionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$titleEn", section.TitleEn);
        cmd.Parameters.AddWithValue("$titleAr", (object?)section.TitleAr ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$titleCop", (object?)section.TitleCop ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$canonicalOrder", section.CanonicalOrder);
        cmd.Parameters.AddWithValue("$slotKey", (object?)section.SlotKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$liturgicalRuleJson", (object?)section.LiturgicalRuleJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$isPinnedQuickJump", section.IsPinnedQuickJump ? 1 : 0);
        cmd.Parameters.AddWithValue("$sourcePageRange", (object?)section.SourcePageRange ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$isSkipped", section.IsSkipped ? 1 : 0);
        cmd.Parameters.AddWithValue("$commentaryEn", string.IsNullOrWhiteSpace(section.CommentaryEn) ? DBNull.Value : section.CommentaryEn.Trim());
        cmd.Parameters.AddWithValue("$commentaryAr", string.IsNullOrWhiteSpace(section.CommentaryAr) ? DBNull.Value : section.CommentaryAr.Trim());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> SetSectionPinAsync(string sectionId, bool isPinned, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Section SET IsPinnedQuickJump = $pinned WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$pinned", isPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", sectionId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> SetSectionSkippedAsync(string sectionId, bool isSkipped, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Section SET IsSkipped = $skipped WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$skipped", isSkipped ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", sectionId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> SetSectionCommentaryAsync(
        string sectionId,
        string? commentaryEn,
        string? commentaryAr,
        CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Section
            SET CommentaryEn = $en, CommentaryAr = $ar
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$en", string.IsNullOrWhiteSpace(commentaryEn) ? DBNull.Value : commentaryEn.Trim());
        cmd.Parameters.AddWithValue("$ar", string.IsNullOrWhiteSpace(commentaryAr) ? DBNull.Value : commentaryAr.Trim());
        cmd.Parameters.AddWithValue("$id", sectionId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<IReadOnlyList<SectionRecord>> GetSectionsByBookAsync(string bookId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                   CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange, IsSkipped,
                   CommentaryEn, CommentaryAr
            FROM Section
            WHERE BookId = $bookId
            ORDER BY CanonicalOrder ASC, Id ASC;
            """;
        cmd.Parameters.AddWithValue("$bookId", bookId);
        var results = new List<SectionRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadSection(reader));
        }
        return results;
    }

    public async Task<IReadOnlyList<SectionTreeNode>> GetSectionTreeAsync(string bookId, CancellationToken ct = default)
    {
        var sections = await GetSectionsByBookAsync(bookId, ct);
        var chunkCounts = await GetChunkCountsByBookAsync(bookId, ct);

        var childrenByParent = sections
            .GroupBy(s => s.ParentSectionId ?? string.Empty)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(s => s.CanonicalOrder).ThenBy(s => s.Id, StringComparer.Ordinal).ToList());

        List<SectionTreeNode> BuildLevel(string parentKey)
        {
            if (!childrenByParent.TryGetValue(parentKey, out var list))
            {
                return [];
            }

            return list
                .Select(sec => new SectionTreeNode(
                    sec,
                    BuildLevel(sec.Id),
                    chunkCounts.GetValueOrDefault(sec.Id, 0)))
                .ToList();
        }

        return BuildLevel(string.Empty);
    }

    public async Task<IReadOnlyList<SectionRecord>> GetPinnedSectionsAsync(CancellationToken ct = default)
    {
        // Preserve exact book-wide canonical traversal order (Book -> Service -> Subsection)
        var books = await GetBooksAsync(ct);
        var results = new List<SectionRecord>();
        foreach (var book in books)
        {
            var tree = await GetSectionTreeAsync(book.Id, ct);
            void CollectPinned(IReadOnlyList<SectionTreeNode> nodes)
            {
                foreach (var node in nodes)
                {
                    if (node.Section.IsPinnedQuickJump)
                    {
                        results.Add(node.Section);
                    }
                    CollectPinned(node.Children);
                }
            }
            CollectPinned(tree);
        }
        return results;
    }

    public async Task UpsertChunkAsync(ChunkRecord chunk, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Chunk (
                Id, SectionId, CanonicalOrder, Label, SpeakerRole,
                IsInaudible, IsSeasonal, LiturgicalRuleJson, CrossRefSectionId,
                ColumnsJson, BlocksJson
            )
            VALUES (
                $id, $sectionId, $canonicalOrder, $label, $speakerRole,
                $isInaudible, $isSeasonal, $liturgicalRuleJson, $crossRefSectionId,
                $columnsJson, $blocksJson
            )
            ON CONFLICT(Id) DO UPDATE SET
                SectionId = excluded.SectionId,
                CanonicalOrder = excluded.CanonicalOrder,
                Label = excluded.Label,
                SpeakerRole = excluded.SpeakerRole,
                IsInaudible = excluded.IsInaudible,
                IsSeasonal = excluded.IsSeasonal,
                LiturgicalRuleJson = excluded.LiturgicalRuleJson,
                CrossRefSectionId = excluded.CrossRefSectionId,
                ColumnsJson = excluded.ColumnsJson,
                BlocksJson = excluded.BlocksJson;
            """;
        cmd.Parameters.AddWithValue("$id", chunk.Id);
        cmd.Parameters.AddWithValue("$sectionId", chunk.SectionId);
        cmd.Parameters.AddWithValue("$canonicalOrder", chunk.CanonicalOrder);
        cmd.Parameters.AddWithValue("$label", (object?)chunk.Label ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$speakerRole", chunk.SpeakerRole);
        cmd.Parameters.AddWithValue("$isInaudible", chunk.IsInaudible ? 1 : 0);
        cmd.Parameters.AddWithValue("$isSeasonal", chunk.IsSeasonal ? 1 : 0);
        cmd.Parameters.AddWithValue("$liturgicalRuleJson", (object?)chunk.LiturgicalRuleJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$crossRefSectionId", (object?)chunk.CrossRefSectionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$columnsJson", chunk.ColumnsJson);
        cmd.Parameters.AddWithValue("$blocksJson", chunk.BlocksJson);
        await cmd.ExecuteNonQueryAsync(ct);

        await SearchRepository.IndexChunkInternalAsync(conn, null, chunk.Id, ct);
    }

    public async Task<IReadOnlyList<ChunkRecord>> GetChunksBySectionAsync(string sectionId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SectionId, CanonicalOrder, Label, SpeakerRole,
                   IsInaudible, IsSeasonal, LiturgicalRuleJson, CrossRefSectionId,
                   ColumnsJson, BlocksJson
            FROM Chunk
            WHERE SectionId = $sectionId
            ORDER BY CanonicalOrder ASC, Id ASC;
            """;
        cmd.Parameters.AddWithValue("$sectionId", sectionId);
        var results = new List<ChunkRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            results.Add(ReadChunk(reader));
        }
        return results;
    }

    public async Task<IReadOnlyList<ChunkRecord>> GetOrderedChunksForBookAsync(string bookId, CancellationToken ct = default)
    {
        var tree = await GetSectionTreeAsync(bookId, ct);
        var orderedSectionIds = new List<string>();
        void Traverse(IReadOnlyList<SectionTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                orderedSectionIds.Add(node.Section.Id);
                Traverse(node.Children);
            }
        }
        Traverse(tree);

        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.Id, c.SectionId, c.CanonicalOrder, c.Label, c.SpeakerRole,
                   c.IsInaudible, c.IsSeasonal, c.LiturgicalRuleJson, c.CrossRefSectionId,
                   c.ColumnsJson, c.BlocksJson
            FROM Chunk c
            INNER JOIN Section s ON s.Id = c.SectionId
            WHERE s.BookId = $bookId
            ORDER BY c.CanonicalOrder ASC, c.Id ASC;
            """;
        cmd.Parameters.AddWithValue("$bookId", bookId);

        var bySection = new Dictionary<string, List<ChunkRecord>>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunk = ReadChunk(reader);
            if (!bySection.TryGetValue(chunk.SectionId, out var list))
            {
                list = [];
                bySection[chunk.SectionId] = list;
            }
            list.Add(chunk);
        }

        var ordered = new List<ChunkRecord>();
        foreach (var secId in orderedSectionIds)
        {
            if (bySection.TryGetValue(secId, out var chunks))
            {
                ordered.AddRange(chunks);
            }
        }
        return ordered;
    }

    public async Task<ChunkRecord?> GetChunkByIdAsync(string chunkId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SectionId, CanonicalOrder, Label, SpeakerRole,
                   IsInaudible, IsSeasonal, LiturgicalRuleJson, CrossRefSectionId,
                   ColumnsJson, BlocksJson
            FROM Chunk
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", chunkId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadChunk(reader) : null;
    }

    public async Task<ChunkWithContext?> GetChunkWithContextAsync(string chunkId, CancellationToken ct = default)
    {
        var chunk = await GetChunkByIdAsync(chunkId, ct);
        if (chunk is null)
        {
            return null;
        }

        var path = new List<SectionRecord>();
        string? currentSectionId = chunk.SectionId;
        BookRecord? book = null;

        while (!string.IsNullOrEmpty(currentSectionId))
        {
            var sec = await GetSectionByIdAsync(currentSectionId, ct);
            if (sec is null)
            {
                break;
            }
            path.Add(sec);
            book ??= await GetBookByIdAsync(sec.BookId, ct);
            currentSectionId = sec.ParentSectionId;
        }

        if (book is null)
        {
            return null;
        }

        path.Reverse();
        return new ChunkWithContext(book, path, chunk);
    }

    public async Task<SectionRecord?> GetSectionByIdAsync(string sectionId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                   CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange, IsSkipped,
                   CommentaryEn, CommentaryAr
            FROM Section
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sectionId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadSection(reader) : null;
    }

    public async Task<bool> SetSectionRuleAsync(string sectionId, string? liturgicalRuleJson, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Section
            SET LiturgicalRuleJson = $rule
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sectionId);
        cmd.Parameters.AddWithValue("$rule", string.IsNullOrWhiteSpace(liturgicalRuleJson) ? DBNull.Value : liturgicalRuleJson.Trim());
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private async Task<Dictionary<string, int>> GetChunkCountsByBookAsync(string bookId, CancellationToken ct)
    {
        await using var conn = connectionFactory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.SectionId, COUNT(*)
            FROM Chunk c
            INNER JOIN Section s ON s.Id = c.SectionId
            WHERE s.BookId = $bookId
            GROUP BY c.SectionId;
            """;
        cmd.Parameters.AddWithValue("$bookId", bookId);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            counts[reader.GetString(0)] = reader.GetInt32(1);
        }
        return counts;
    }

    private static BookRecord ReadBook(SqliteDataReader r) => new(
        Id: r.GetString(0),
        TitleEn: r.GetString(1),
        TitleAr: r.IsDBNull(2) ? null : r.GetString(2),
        TitleCop: r.IsDBNull(3) ? null : r.GetString(3),
        BookType: r.GetString(4),
        CanonicalOrder: r.GetInt32(5),
        DefaultColumnsJson: r.GetString(6));

    private static SectionRecord ReadSection(SqliteDataReader r) => new(
        Id: r.GetString(0),
        BookId: r.GetString(1),
        ParentSectionId: r.IsDBNull(2) ? null : r.GetString(2),
        TitleEn: r.GetString(3),
        TitleAr: r.IsDBNull(4) ? null : r.GetString(4),
        TitleCop: r.IsDBNull(5) ? null : r.GetString(5),
        CanonicalOrder: r.GetInt32(6),
        SlotKey: r.IsDBNull(7) ? null : r.GetString(7),
        LiturgicalRuleJson: r.IsDBNull(8) ? null : r.GetString(8),
        IsPinnedQuickJump: r.GetInt32(9) != 0,
        SourcePageRange: r.IsDBNull(10) ? null : r.GetString(10),
        IsSkipped: r.GetInt32(11) != 0,
        CommentaryEn: r.IsDBNull(12) ? null : r.GetString(12),
        CommentaryAr: r.IsDBNull(13) ? null : r.GetString(13));

    private static ChunkRecord ReadChunk(SqliteDataReader r) => new(
        Id: r.GetString(0),
        SectionId: r.GetString(1),
        CanonicalOrder: r.GetInt32(2),
        Label: r.IsDBNull(3) ? null : r.GetString(3),
        SpeakerRole: r.GetString(4),
        IsInaudible: r.GetInt32(5) != 0,
        IsSeasonal: r.GetInt32(6) != 0,
        LiturgicalRuleJson: r.IsDBNull(7) ? null : r.GetString(7),
        CrossRefSectionId: r.IsDBNull(8) ? null : r.GetString(8),
        ColumnsJson: r.GetString(9),
        BlocksJson: r.GetString(10));
}
