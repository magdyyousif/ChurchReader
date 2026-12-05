using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class DatabaseAndCanonicalOrderingTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private readonly DatabaseMigrator _migrator;
    private readonly LibraryRepository _library;
    private readonly LiveStateRepository _liveState;

    public DatabaseAndCanonicalOrderingTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-test-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
        _migrator = new DatabaseMigrator(_factory);
        _migrator.Migrate();
        _library = new LibraryRepository(_factory);
        _liveState = new LiveStateRepository(_factory);
    }

    [Fact]
    public void Migrate_CreatesTablesEnablesWalAndIsIdempotent()
    {
        // Re-running migration should succeed without duplicating SchemaVersion rows.
        _migrator.Migrate();

        using var conn = _factory.CreateConnection();

        using var walCmd = conn.CreateCommand();
        walCmd.CommandText = "PRAGMA journal_mode;";
        var journalMode = (string?)walCmd.ExecuteScalar();
        Assert.Equal("wal", journalMode?.ToLowerInvariant());

        using var fkCmd = conn.CreateCommand();
        fkCmd.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, fkCmd.ExecuteScalar());

        using var versionCmd = conn.CreateCommand();
        versionCmd.CommandText = "SELECT COUNT(*) FROM SchemaVersion;";
        var countBefore = (long)versionCmd.ExecuteScalar()!;
        Assert.True(countBefore >= 2);

        _migrator.Migrate();
        Assert.Equal(countBefore, (long)versionCmd.ExecuteScalar()!);
    }

    [Fact]
    public async Task ForeignKeys_RejectChunkForMissingSection()
    {
        var orphanChunk = new ChunkRecord(
            Id: "orphan-1",
            SectionId: "non-existent-section",
            CanonicalOrder: 10,
            Label: "Orphan",
            SpeakerRole: "P",
            IsInaudible: false,
            IsSeasonal: false,
            LiturgicalRuleJson: null,
            CrossRefSectionId: null,
            ColumnsJson: "[\"en\"]",
            BlocksJson: "[]");

        await Assert.ThrowsAsync<SqliteException>(() => _library.UpsertChunkAsync(orphanChunk));
    }

    [Fact]
    public async Task CanonicalOrdering_PreservesNestedThreeLevelHierarchyAndSlotKeys()
    {
        // Insert books out of canonical order
        await _library.UpsertBookAsync(new BookRecord("katameros", "Annual Katameros", "القطمارس السنوي", null, "DailyReadings", 20, "[\"en\",\"ar\"]"));
        await _library.UpsertBookAsync(new BookRecord("euchologion", "The Holy Euchologion", "الخولاجي المقدس", "Ⲡⲓⲉⲩⲭⲟⲗⲟⲅⲓⲟⲛ ⲉⲑⲟⲩⲁⲃ", "Liturgical", 10, "[\"en\",\"cop\",\"ar\"]"));

        var books = await _library.GetBooksAsync();
        Assert.Equal(["euchologion", "katameros"], books.Select(b => b.Id).ToArray());

        // Insert 3-level nested sections (Book -> Service -> Section -> SubSection) out of order
        await _library.UpsertSectionAsync(new SectionRecord("svc-basil", "euchologion", null, "Liturgy of St. Basil", "قداس القديس باسيليوس", null, 20, null, null, false, "140-310"));
        await _library.UpsertSectionAsync(new SectionRecord("svc-vespers", "euchologion", null, "Vespers & Matins Incense", "رفع بخور عشية وباكر", null, 10, null, null, false, "1-110"));

        // Children under Vespers (out of order)
        await _library.UpsertSectionAsync(new SectionRecord("sec-gospel-lent", "euchologion", "svc-vespers", "Gospel Response (Great Lent)", null, null, 20, "vespers.gospel-response", "{\"seasons\":[\"GreatLent\"]}", false, "55"));
        await _library.UpsertSectionAsync(new SectionRecord("sec-gospel-annual", "euchologion", "svc-vespers", "Gospel Response (Annual)", null, null, 20, "vespers.gospel-response", null, false, "54"));
        await _library.UpsertSectionAsync(new SectionRecord("sec-thanksgiving", "euchologion", "svc-vespers", "Prayer of Thanksgiving", "صلاة الشكر", "Ⲡⲓϣⲉⲡϩⲙⲟⲧ", 10, null, null, true, "1-4"));

        // Level-3 child under Prayer of Thanksgiving
        await _library.UpsertSectionAsync(new SectionRecord("sub-thanks-inaudible", "euchologion", "sec-thanksgiving", "Inaudible Priest Prayer", null, null, 15, null, null, false, "3"));

        // Insert chunks out of canonical order across sections
        await _library.UpsertChunkAsync(new ChunkRecord("c-basil-1", "svc-basil", 10, "Opening", "P", false, false, null, null, "[\"en\",\"cop\",\"ar\"]", "[]"));
        await _library.UpsertChunkAsync(new ChunkRecord("c-thanks-2", "sec-thanksgiving", 20, "Verse 2", "C", false, false, null, null, "[\"en\",\"cop\",\"ar\"]", "[]"));
        await _library.UpsertChunkAsync(new ChunkRecord("c-thanks-1", "sec-thanksgiving", 10, "Verse 1", "P", false, false, null, null, "[\"en\",\"cop\",\"ar\"]", "[]"));
        await _library.UpsertChunkAsync(new ChunkRecord("c-inaudible-1", "sub-thanks-inaudible", 10, "Silent", "P", true, false, null, null, "[\"en\",\"cop\",\"ar\"]", "[]"));
        await _library.UpsertChunkAsync(new ChunkRecord("c-gospel-annual-1", "sec-gospel-annual", 10, "Annual", "C", false, false, null, null, "[\"en\",\"cop\",\"ar\"]", "[]"));
        await _library.UpsertChunkAsync(new ChunkRecord("c-gospel-lent-1", "sec-gospel-lent", 10, "Lent", "C", false, true, null, null, "[\"en\",\"cop\",\"ar\"]", "[]"));

        var tree = await _library.GetSectionTreeAsync("euchologion");
        Assert.Equal(2, tree.Count);
        Assert.Equal("svc-vespers", tree[0].Section.Id);
        Assert.Equal("svc-basil", tree[1].Section.Id);

        var vespersChildren = tree[0].Children;
        Assert.Equal(3, vespersChildren.Count);
        Assert.Equal("sec-thanksgiving", vespersChildren[0].Section.Id);
        Assert.Equal(2, vespersChildren[0].ChunkCount);
        Assert.Single(vespersChildren[0].Children);
        Assert.Equal("sub-thanks-inaudible", vespersChildren[0].Children[0].Section.Id);

        // SlotKey siblings preserved cleanly at CanonicalOrder = 20
        Assert.Equal("vespers.gospel-response", vespersChildren[1].Section.SlotKey);
        Assert.Equal("vespers.gospel-response", vespersChildren[2].Section.SlotKey);

        // Depth-first canonical chunk ordering across entire book
        var orderedChunks = await _library.GetOrderedChunksForBookAsync("euchologion");
        Assert.Equal(
            ["c-thanks-1", "c-thanks-2", "c-inaudible-1", "c-gospel-annual-1", "c-gospel-lent-1", "c-basil-1"],
            orderedChunks.Select(c => c.Id).ToArray());

        // Chunk breadcrumb path resolves 3 levels cleanly
        var ctx = await _library.GetChunkWithContextAsync("c-inaudible-1");
        Assert.NotNull(ctx);
        Assert.Equal("euchologion", ctx!.Book.Id);
        Assert.Equal(["svc-vespers", "sec-thanksgiving", "sub-thanks-inaudible"], ctx.SectionPath.Select(s => s.Id).ToArray());

        // Pinned quick-jump query
        var pinned = await _library.GetPinnedSectionsAsync();
        Assert.Single(pinned);
        Assert.Equal("sec-thanksgiving", pinned[0].Id);
    }

    [Fact]
    public async Task LiveState_InitializesAndIncrementsRevisionAtomically()
    {
        var initial = await _liveState.GetAsync();
        Assert.Equal("Reading", initial.Mode);
        Assert.Equal("warm-dark", initial.Theme);
        Assert.Equal(1, initial.Revision);

        var updated = await _liveState.UpdateAsync(s => s with
        {
            Mode = "Standby",
            Theme = "warm-light",
            CopticDateOverride = "1743-04-29",
            UseVespersNextDay = true
        });

        Assert.Equal(2, updated.Revision);
        Assert.Equal("Standby", updated.Mode);
        Assert.Equal("warm-light", updated.Theme);
        Assert.Equal("1743-04-29", updated.CopticDateOverride);
        Assert.True(updated.UseVespersNextDay);

        var persisted = await _liveState.GetAsync();
        Assert.Equal(2, persisted.Revision);
        Assert.Equal("Standby", persisted.Mode);
    }

    [Fact]
    public async Task BooksEndpoint_ReturnsCanonicalOrderOverHttp()
    {
        await _library.UpsertBookAsync(new BookRecord("b2", "Second", null, null, "Liturgical", 20, "[\"en\"]"));
        await _library.UpsertBookAsync(new BookRecord("b1", "First", null, null, "Liturgical", 10, "[\"en\"]"));

        await using var appFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ChurchReader:DatabasePath"] = _dbPath
                    });
                });
            });

        using var client = appFactory.CreateClient();
        var response = await client.GetAsync("/api/books");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal("b1", json[0].GetProperty("id").GetString());
        Assert.Equal("b2", json[1].GetProperty("id").GetString());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* ignore cleanup lock */ }
            }
        }
    }
}
