using System.Text.Json;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Data.Search;
using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data.ImportExport;

public sealed class BookImportExportService(
    ISqliteConnectionFactory connectionFactory,
    SearchRepository searchRepository)
{
    public const string CurrentSchemaVersion = "1.0";

    public static readonly JsonSerializerOptions CanonicalJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public async Task ImportBookAsync(BookPackageDto package, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Book is null || string.IsNullOrWhiteSpace(package.Book.Id))
        {
            throw new ArgumentException("Book.Id is required.", nameof(package));
        }

        await using var conn = connectionFactory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        await UpsertBookPackageInternalAsync(conn, tx, package, ct);

        if (package.LiturgicalVariables is not null)
        {
            await UpsertVariablesInternalAsync(conn, tx, package.LiturgicalVariables, ct);
        }

        if (package.ChurchProfile is not null)
        {
            await UpsertChurchProfileInternalAsync(conn, tx, package.ChurchProfile, ct);
        }

        await tx.CommitAsync(ct);
        await searchRepository.RebuildIndexAsync(ct);
    }

    public async Task<BookPackageDto?> ExportBookAsync(string bookId, CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();

        BookDto? book = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT Id, TitleEn, TitleAr, TitleCop, BookType, CanonicalOrder, DefaultColumnsJson
                FROM Book
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", bookId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                book = new BookDto(
                    Id: r.GetString(0),
                    TitleEn: r.GetString(1),
                    TitleAr: r.IsDBNull(2) ? null : r.GetString(2),
                    TitleCop: r.IsDBNull(3) ? null : r.GetString(3),
                    BookType: r.GetString(4),
                    CanonicalOrder: r.GetInt32(5),
                    DefaultColumns: DeserializeList<string>(r.GetString(6)));
            }
        }

        if (book is null)
        {
            return null;
        }

        var chunksBySection = new Dictionary<string, List<ChunkPackageDto>>(StringComparer.Ordinal);
        await using (var cmd = conn.CreateCommand())
        {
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
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var sectionId = r.GetString(1);
                if (!chunksBySection.TryGetValue(sectionId, out var list))
                {
                    list = [];
                    chunksBySection[sectionId] = list;
                }

                list.Add(new ChunkPackageDto(
                    Id: r.GetString(0),
                    CanonicalOrder: r.GetInt32(2),
                    Label: r.IsDBNull(3) ? null : r.GetString(3),
                    SpeakerRole: r.GetString(4),
                    IsInaudible: r.GetInt32(5) != 0,
                    IsSeasonal: r.GetInt32(6) != 0,
                    LiturgicalRuleJson: r.IsDBNull(7) ? null : r.GetString(7),
                    CrossRefSectionId: r.IsDBNull(8) ? null : r.GetString(8),
                    Columns: DeserializeList<string>(r.GetString(9)),
                    Blocks: DeserializeList<ChunkBlock>(r.GetString(10))));
            }
        }

        var sections = new List<SectionPackageDto>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT Id, ParentSectionId, TitleEn, TitleAr, TitleCop,
                       CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange,
                       CommentaryEn, CommentaryAr
                FROM Section
                WHERE BookId = $bookId
                ORDER BY CanonicalOrder ASC, Id ASC;
                """;
            cmd.Parameters.AddWithValue("$bookId", bookId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var secId = r.GetString(0);
                sections.Add(new SectionPackageDto(
                    Id: secId,
                    ParentSectionId: r.IsDBNull(1) ? null : r.GetString(1),
                    TitleEn: r.GetString(2),
                    TitleAr: r.IsDBNull(3) ? null : r.GetString(3),
                    TitleCop: r.IsDBNull(4) ? null : r.GetString(4),
                    CanonicalOrder: r.GetInt32(5),
                    SlotKey: r.IsDBNull(6) ? null : r.GetString(6),
                    LiturgicalRuleJson: r.IsDBNull(7) ? null : r.GetString(7),
                    IsPinnedQuickJump: r.GetInt32(8) != 0,
                    SourcePageRange: r.IsDBNull(9) ? null : r.GetString(9),
                    Chunks: chunksBySection.GetValueOrDefault(secId, []),
                    CommentaryEn: r.IsDBNull(10) ? null : r.GetString(10),
                    CommentaryAr: r.IsDBNull(11) ? null : r.GetString(11)));
            }
        }

        var orderedSections = OrderSectionsTopologically(sections);
        return new BookPackageDto(CurrentSchemaVersion, book, orderedSections);
    }

    public async Task<LibraryBackupDto> ExportLibraryAsync(CancellationToken ct = default)
    {
        await using var conn = connectionFactory.CreateConnection();

        var bookIds = new List<string>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id FROM Book ORDER BY CanonicalOrder ASC, Id ASC;";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                bookIds.Add(r.GetString(0));
            }
        }

        var books = new List<BookPackageDto>();
        foreach (var id in bookIds)
        {
            var pkg = await ExportBookAsync(id, ct);
            if (pkg is not null)
            {
                books.Add(pkg);
            }
        }

        var variables = await ReadVariablesAsync(conn, ct);
        var profile = await ReadChurchProfileAsync(conn, ct);

        return new LibraryBackupDto(CurrentSchemaVersion, books, variables, profile);
    }

    public async Task ImportLibraryAsync(LibraryBackupDto backup, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(backup);

        await using var conn = connectionFactory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        foreach (var bookPkg in backup.Books)
        {
            await UpsertBookPackageInternalAsync(conn, tx, bookPkg, ct);
        }

        await UpsertVariablesInternalAsync(conn, tx, backup.LiturgicalVariables, ct);
        await UpsertChurchProfileInternalAsync(conn, tx, backup.ChurchProfile, ct);

        await tx.CommitAsync(ct);
        await searchRepository.RebuildIndexAsync(ct);
    }

    private static async Task UpsertBookPackageInternalAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        BookPackageDto package,
        CancellationToken ct)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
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
            cmd.Parameters.AddWithValue("$id", package.Book.Id);
            cmd.Parameters.AddWithValue("$titleEn", package.Book.TitleEn);
            cmd.Parameters.AddWithValue("$titleAr", (object?)package.Book.TitleAr ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$titleCop", (object?)package.Book.TitleCop ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$bookType", package.Book.BookType);
            cmd.Parameters.AddWithValue("$canonicalOrder", package.Book.CanonicalOrder);
            cmd.Parameters.AddWithValue("$defaultColumnsJson", JsonSerializer.Serialize(package.Book.DefaultColumns, CanonicalJsonOptions));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Insert sections topologically (parents before children) so self-FK always resolves
        var orderedSections = OrderSectionsTopologically(package.Sections);
        foreach (var sec in orderedSections)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Section (
                    Id, BookId, ParentSectionId, TitleEn, TitleAr, TitleCop,
                    CanonicalOrder, SlotKey, LiturgicalRuleJson, IsPinnedQuickJump, SourcePageRange,
                    CommentaryEn, CommentaryAr
                )
                VALUES (
                    $id, $bookId, $parentSectionId, $titleEn, $titleAr, $titleCop,
                    $canonicalOrder, $slotKey, $liturgicalRuleJson, $isPinnedQuickJump, $sourcePageRange,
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
            cmd.Parameters.AddWithValue("$id", sec.Id);
            cmd.Parameters.AddWithValue("$bookId", package.Book.Id);
            cmd.Parameters.AddWithValue("$parentSectionId", (object?)sec.ParentSectionId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$titleEn", sec.TitleEn);
            cmd.Parameters.AddWithValue("$titleAr", (object?)sec.TitleAr ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$titleCop", (object?)sec.TitleCop ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$canonicalOrder", sec.CanonicalOrder);
            cmd.Parameters.AddWithValue("$slotKey", (object?)sec.SlotKey ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$liturgicalRuleJson", (object?)sec.LiturgicalRuleJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$isPinnedQuickJump", sec.IsPinnedQuickJump ? 1 : 0);
            cmd.Parameters.AddWithValue("$sourcePageRange", (object?)sec.SourcePageRange ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$commentaryEn", string.IsNullOrWhiteSpace(sec.CommentaryEn) ? DBNull.Value : sec.CommentaryEn.Trim());
            cmd.Parameters.AddWithValue("$commentaryAr", string.IsNullOrWhiteSpace(sec.CommentaryAr) ? DBNull.Value : sec.CommentaryAr.Trim());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Insert chunks after ALL sections exist so CrossRefSectionId FKs resolve cleanly
        foreach (var sec in orderedSections)
        {
            foreach (var chunk in sec.Chunks.OrderBy(c => c.CanonicalOrder).ThenBy(c => c.Id, StringComparer.Ordinal))
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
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
                cmd.Parameters.AddWithValue("$sectionId", sec.Id);
                cmd.Parameters.AddWithValue("$canonicalOrder", chunk.CanonicalOrder);
                cmd.Parameters.AddWithValue("$label", (object?)chunk.Label ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$speakerRole", chunk.SpeakerRole);
                cmd.Parameters.AddWithValue("$isInaudible", chunk.IsInaudible ? 1 : 0);
                cmd.Parameters.AddWithValue("$isSeasonal", chunk.IsSeasonal ? 1 : 0);
                cmd.Parameters.AddWithValue("$liturgicalRuleJson", (object?)chunk.LiturgicalRuleJson ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$crossRefSectionId", (object?)chunk.CrossRefSectionId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$columnsJson", JsonSerializer.Serialize(chunk.Columns, CanonicalJsonOptions));
                cmd.Parameters.AddWithValue("$blocksJson", JsonSerializer.Serialize(chunk.Blocks, CanonicalJsonOptions));
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        // Prune stale chunks & sections of this book that are no longer in the imported package
        var incomingSectionIds = new HashSet<string>(orderedSections.Select(s => s.Id), StringComparer.Ordinal);
        var incomingChunkIds = new HashSet<string>(
            orderedSections.SelectMany(s => s.Chunks).Select(c => c.Id),
            StringComparer.Ordinal);

        var staleChunkIds = new List<string>();
        await using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = """
                SELECT c.Id
                FROM Chunk c
                INNER JOIN Section s ON s.Id = c.SectionId
                WHERE s.BookId = $bookId;
                """;
            q.Parameters.AddWithValue("$bookId", package.Book.Id);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var id = r.GetString(0);
                if (!incomingChunkIds.Contains(id))
                {
                    staleChunkIds.Add(id);
                }
            }
        }

        foreach (var staleChunkId in staleChunkIds)
        {
            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM Chunk WHERE Id = $id;";
            del.Parameters.AddWithValue("$id", staleChunkId);
            await del.ExecuteNonQueryAsync(ct);
        }

        var staleSectionIds = new List<string>();
        await using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT Id FROM Section WHERE BookId = $bookId;";
            q.Parameters.AddWithValue("$bookId", package.Book.Id);
            await using var r = await q.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var id = r.GetString(0);
                if (!incomingSectionIds.Contains(id))
                {
                    staleSectionIds.Add(id);
                }
            }
        }

        // Delete stale sections (children before parents via simple multi-pass or cascade)
        foreach (var staleSecId in staleSectionIds)
        {
            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM Section WHERE Id = $id;";
            del.Parameters.AddWithValue("$id", staleSecId);
            await del.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task UpsertVariablesInternalAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        IReadOnlyList<LiturgicalVariablePackageDto> variables,
        CancellationToken ct)
    {
        foreach (var v in variables)
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO LiturgicalVariable (Key, Description, Category)
                    VALUES ($key, $desc, $cat)
                    ON CONFLICT(Key) DO UPDATE SET
                        Description = excluded.Description,
                        Category = excluded.Category;
                    """;
                cmd.Parameters.AddWithValue("$key", v.Key);
                cmd.Parameters.AddWithValue("$desc", (object?)v.Description ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$cat", v.Category);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            foreach (var opt in v.Options)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO LiturgicalVariableOption (
                        Id, VariableKey, Priority, LiturgicalRuleJson, ValueEn, ValueCop, ValueAr
                    ) VALUES (
                        $id, $varKey, $priority, $ruleJson, $en, $cop, $ar
                    )
                    ON CONFLICT(Id) DO UPDATE SET
                        VariableKey = excluded.VariableKey,
                        Priority = excluded.Priority,
                        LiturgicalRuleJson = excluded.LiturgicalRuleJson,
                        ValueEn = excluded.ValueEn,
                        ValueCop = excluded.ValueCop,
                        ValueAr = excluded.ValueAr;
                    """;
                cmd.Parameters.AddWithValue("$id", opt.Id);
                cmd.Parameters.AddWithValue("$varKey", v.Key);
                cmd.Parameters.AddWithValue("$priority", opt.Priority);
                cmd.Parameters.AddWithValue("$ruleJson", (object?)opt.LiturgicalRuleJson ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$en", (object?)opt.ValueEn ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$cop", (object?)opt.ValueCop ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ar", (object?)opt.ValueAr ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }
    }

    private static async Task UpsertChurchProfileInternalAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        IReadOnlyList<ChurchProfileEntry> entries,
        CancellationToken ct)
    {
        foreach (var e in entries)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO ChurchProfile (Key, ValueEn, ValueCop, ValueAr)
                VALUES ($key, $en, $cop, $ar)
                ON CONFLICT(Key) DO UPDATE SET
                    ValueEn = excluded.ValueEn,
                    ValueCop = excluded.ValueCop,
                    ValueAr = excluded.ValueAr;
                """;
            cmd.Parameters.AddWithValue("$key", e.Key);
            cmd.Parameters.AddWithValue("$en", (object?)e.ValueEn ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$cop", (object?)e.ValueCop ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ar", (object?)e.ValueAr ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<IReadOnlyList<LiturgicalVariablePackageDto>> ReadVariablesAsync(
        SqliteConnection conn,
        CancellationToken ct)
    {
        var optionsByKey = new Dictionary<string, List<LiturgicalVariableOptionDto>>(StringComparer.Ordinal);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT Id, VariableKey, Priority, LiturgicalRuleJson, ValueEn, ValueCop, ValueAr
                FROM LiturgicalVariableOption
                ORDER BY VariableKey ASC, Priority DESC, Id ASC;
                """;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var key = r.GetString(1);
                if (!optionsByKey.TryGetValue(key, out var list))
                {
                    list = [];
                    optionsByKey[key] = list;
                }
                list.Add(new LiturgicalVariableOptionDto(
                    Id: r.GetString(0),
                    Priority: r.GetInt32(2),
                    LiturgicalRuleJson: r.IsDBNull(3) ? null : r.GetString(3),
                    ValueEn: r.IsDBNull(4) ? null : r.GetString(4),
                    ValueCop: r.IsDBNull(5) ? null : r.GetString(5),
                    ValueAr: r.IsDBNull(6) ? null : r.GetString(6)));
            }
        }

        var result = new List<LiturgicalVariablePackageDto>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Key, Description, Category FROM LiturgicalVariable ORDER BY Key ASC;";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var key = r.GetString(0);
                result.Add(new LiturgicalVariablePackageDto(
                    Key: key,
                    Description: r.IsDBNull(1) ? null : r.GetString(1),
                    Category: r.GetString(2),
                    Options: optionsByKey.GetValueOrDefault(key, [])));
            }
        }
        return result;
    }

    private static async Task<IReadOnlyList<ChurchProfileEntry>> ReadChurchProfileAsync(
        SqliteConnection conn,
        CancellationToken ct)
    {
        var list = new List<ChurchProfileEntry>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Key, ValueEn, ValueCop, ValueAr FROM ChurchProfile ORDER BY Key ASC;";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ChurchProfileEntry(
                Key: r.GetString(0),
                ValueEn: r.IsDBNull(1) ? null : r.GetString(1),
                ValueCop: r.IsDBNull(2) ? null : r.GetString(2),
                ValueAr: r.IsDBNull(3) ? null : r.GetString(3)));
        }
        return list;
    }

    private static IReadOnlyList<SectionPackageDto> OrderSectionsTopologically(IReadOnlyList<SectionPackageDto> sections)
    {
        var byParent = sections
            .GroupBy(s => s.ParentSectionId ?? string.Empty)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(s => s.CanonicalOrder).ThenBy(s => s.Id, StringComparer.Ordinal).ToList());

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<SectionPackageDto>(sections.Count);

        void Visit(string parentKey)
        {
            if (!byParent.TryGetValue(parentKey, out var children))
            {
                return;
            }
            foreach (var child in children)
            {
                if (visited.Add(child.Id))
                {
                    ordered.Add(child);
                    Visit(child.Id);
                }
            }
        }

        Visit(string.Empty);

        // Append any remaining sections if parent was external
        foreach (var sec in sections.OrderBy(s => s.CanonicalOrder).ThenBy(s => s.Id, StringComparer.Ordinal))
        {
            if (visited.Add(sec.Id))
            {
                ordered.Add(sec);
            }
        }

        return ordered;
    }

    private static IReadOnlyList<T> DeserializeList<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        return JsonSerializer.Deserialize<List<T>>(json, CanonicalJsonOptions) ?? [];
    }
}
