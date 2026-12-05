using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Data.Search;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class SearchEngineTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private readonly LibraryRepository _library;
    private readonly SearchRepository _search;

    public SearchEngineTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-search-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
        new DatabaseMigrator(_factory).Migrate();
        _library = new LibraryRepository(_factory);
        _search = new SearchRepository(_factory);
    }

    [Fact]
    public void ArabicTextNormalizer_StripsTashkeelKashidaAndNormalizesVariants()
    {
        Assert.Equal("المجد لله", ArabicTextNormalizer.Normalize("اَلْمَجْدُ لِلّٰهِ"));
        Assert.Equal("ارحمنا", ArabicTextNormalizer.Normalize("إرحمنـــــــا"));
        Assert.Equal("صلاه علي", ArabicTextNormalizer.Normalize("صلاةٌ عَلَى"));
        Assert.Equal("امين", ArabicTextNormalizer.Normalize("آمِينَ"));
    }

    [Fact]
    public async Task SearchAsync_MatchesArabicEnglishAndCopticAcrossBooks()
    {
        await _library.UpsertBookAsync(new BookRecord("euch", "The Holy Euchologion", "الخولاجي المقدس", "Ⲡⲓⲉⲩⲭⲟⲗⲟⲅⲓⲟⲛ", "Liturgical", 10, "[\"en\",\"cop\",\"ar\"]"));
        await _library.UpsertBookAsync(new BookRecord("agpeya", "The Agpeya", "الأجبية", null, "Liturgical", 20, "[\"en\",\"ar\"]"));

        await _library.UpsertSectionAsync(new SectionRecord("sec-thanks", "euch", null, "Prayer of Thanksgiving", "صلاة الشكر", "Ⲡⲓϣⲉⲡϩⲙⲟⲧ", 10, null, null, true, "1-4"));
        await _library.UpsertSectionAsync(new SectionRecord("sec-prime", "agpeya", null, "Prime Hour", "صلاة باكر", null, 10, null, null, false, "1-10"));

        var thanksBlocks = JsonSerializer.Serialize(new[]
        {
            new ChunkBlock(
                Type: "verse",
                Speaker: "P",
                En: "Let us give thanks to the beneficent and merciful God.",
                Cop: "Ⲙⲁⲣⲉⲛϣⲉⲡϩⲙⲟⲧ ⲛ̀ⲧⲟⲧϥ ⲙ̀ⲡⲓⲣⲉϥⲉⲣⲡⲉⲑⲛⲁⲛⲉϥ",
                Ar: "فَلْنَشْكُرْ صَانِعَ الخَيْرَاتِ الرَّحُومَ اللهَ إرحمنـــــــا")
        });

        var primeBlocks = JsonSerializer.Serialize(new[]
        {
            new ChunkBlock(
                Type: "verse",
                Speaker: "C",
                En: "Glory to God in the highest and on earth peace.",
                Ar: "اَلْمَجْدُ لِلّٰهِ فِي الأَعَالِي وَعَلَى الأَرْضِ السَّلَامُ")
        });

        await _library.UpsertChunkAsync(new ChunkRecord("c-thanks-1", "sec-thanks", 10, "Opening", "P", false, false, null, null, "[\"en\",\"cop\",\"ar\"]", thanksBlocks));
        await _library.UpsertChunkAsync(new ChunkRecord("c-prime-1", "sec-prime", 10, "Doxology", "C", false, false, null, null, "[\"en\",\"ar\"]", primeBlocks));

        // 1. Arabic without tashkeel matches vocalized Arabic
        var arGlory = await _search.SearchAsync("المجد");
        Assert.Single(arGlory);
        Assert.Equal("c-prime-1", arGlory[0].ChunkId);

        // 2. Arabic without hamza/kashida matches kashida-stretched Arabic
        var arMercy = await _search.SearchAsync("ارحمنا");
        Assert.Single(arMercy);
        Assert.Equal("c-thanks-1", arMercy[0].ChunkId);

        // 3. English prefix search
        var enHits = await _search.SearchAsync("benefic");
        Assert.Single(enHits);
        Assert.Equal("c-thanks-1", enHits[0].ChunkId);

        // 4. Unicode Coptic search
        var copHits = await _search.SearchAsync("Ⲙⲁⲣⲉⲛϣⲉⲡϩⲙⲟⲧ");
        Assert.Single(copHits);
        Assert.Equal("c-thanks-1", copHits[0].ChunkId);

        // 5. Book filter
        var filtered = await _search.SearchAsync("صلاه", bookId: "agpeya");
        Assert.Single(filtered);
        Assert.Equal("agpeya", filtered[0].BookId);

        // 6. Punctuation / FTS5 operators never throw
        var safeHits = await _search.SearchAsync("benefic* OR (\"test\" -foo:bar)");
        Assert.NotNull(safeHits);
    }

    [Fact]
    public async Task SearchAsync_PerformsUnder20msAcross5000Chunks()
    {
        await _library.UpsertBookAsync(new BookRecord("perf-book", "Performance Book", "كتاب الأداء", null, "Liturgical", 10, "[\"en\",\"ar\"]"));
        await _library.UpsertSectionAsync(new SectionRecord("perf-sec", "perf-book", null, "Large Section", "قسم كبير", null, 10, null, null, false, null));

        // Bulk insert 5,000 chunks directly inside a single transaction, then rebuild FTS5 index
        await using (var conn = _factory.CreateConnection())
        await using (var tx = (SqliteTransaction)await conn.BeginTransactionAsync())
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Chunk (Id, SectionId, CanonicalOrder, Label, SpeakerRole, IsInaudible, IsSeasonal, ColumnsJson, BlocksJson)
                VALUES ($id, 'perf-sec', $ord, $lbl, 'C', 0, 0, '["en","ar"]', $blocks);
                """;
            var pId = cmd.Parameters.Add("$id", SqliteType.Text);
            var pOrd = cmd.Parameters.Add("$ord", SqliteType.Integer);
            var pLbl = cmd.Parameters.Add("$lbl", SqliteType.Text);
            var pBlocks = cmd.Parameters.Add("$blocks", SqliteType.Text);

            for (var i = 0; i < 5000; i++)
            {
                pId.Value = $"perf-{i:D5}";
                pOrd.Value = i;
                pLbl.Value = $"Verse {i}";
                var extra = i == 3456
                    ? "Unique Resurrection Pascha Hymn اَلْمَسِيحُ قَامَ مِنَ الأَمْوَاتِ"
                    : $"Lord have mercy upon us in verse {i} يا رب ارحمنا في العدد {i}";
                pBlocks.Value = $"[{{\"type\":\"verse\",\"en\":\"{extra}\",\"ar\":\"{extra}\"}}]";
                await cmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        await _search.RebuildIndexAsync();

        // Warm up once
        var warm = await _search.SearchAsync("المسيح قام");
        Assert.Single(warm);
        Assert.Equal("perf-03456", warm[0].ChunkId);

        // Measure 10 consecutive searches and verify average is well under 20ms
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
        {
            var res = await _search.SearchAsync("المسيح قام");
            Assert.Single(res);
        }
        sw.Stop();

        var avgMs = sw.Elapsed.TotalMilliseconds / 10.0;
        Assert.True(avgMs < 20.0, $"Expected FTS5 search average < 20ms across 5,000 chunks, actual was {avgMs:F2}ms");
    }

    [Fact]
    public async Task SearchHttpEndpoint_ReturnsJsonHits()
    {
        await _library.UpsertBookAsync(new BookRecord("euch", "The Holy Euchologion", "الخولاجي المقدس", null, "Liturgical", 10, "[\"en\",\"ar\"]"));
        await _library.UpsertSectionAsync(new SectionRecord("sec-1", "euch", null, "Reconciliation", "صلاة الصلح", null, 10, null, null, false, null));
        await _library.UpsertChunkAsync(new ChunkRecord("c-1", "sec-1", 10, "V1", "P", false, false, null, null, "[\"en\",\"ar\"]",
            "[{\"type\":\"verse\",\"en\":\"O God the Great the Eternal\",\"ar\":\"يا الله العظيم الأبدي\"}]"));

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
        var response = await client.GetAsync("/api/search?q=" + Uri.EscapeDataString("العظيم الابدي"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var hits = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, hits.GetArrayLength());
        Assert.Equal("c-1", hits[0].GetProperty("chunkId").GetString());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }
    }
}
