using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Data.Search;
using ChurchReader.Server.Data.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class LiturgicalVariableResolverTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private readonly LibraryRepository _library;
    private readonly LiturgicalVariableRepository _varRepo;
    private readonly CopticCalendarService _cal = new();
    private readonly LiturgicalVariableResolver _resolver;

    public LiturgicalVariableResolverTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-vars-{Guid.NewGuid():N}.db");
        _factory = new SqliteConnectionFactory(_dbPath);
        new DatabaseMigrator(_factory).Migrate();
        _library = new LibraryRepository(_factory);
        _varRepo = new LiturgicalVariableRepository(_factory);
        _resolver = new LiturgicalVariableResolver(_varRepo, new LiturgicalRuleEvaluator());

        var seeder = new SampleLibrarySeeder(
            new BookImportExportService(_factory, new SearchRepository(_factory)),
            new LiveStateRepository(_factory));
        seeder.SeedAsync().GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData(1741, 4, 29, "was born", "ⲁⲩⲙⲁⲥⲕ", "ولدت")]        // 29 Kiahk (Nativity)
    [InlineData(1741, 5, 11, "was baptised", "ⲁⲕϭⲓⲱⲙⲥ", "اعتمدت")] // 11 Touba (Theophany)
    [InlineData(1741, 1, 17, "was crucified", "ⲁⲩⲁϣⲕ", "صلبت")]    // 17 Tout (Cross)
    [InlineData(1741, 7, 10, "was crucified", "ⲁⲩⲁϣⲕ", "صلبت")]    // 10 Baramhat (Cross)
    [InlineData(1741, 7, 29, "has risen", "ⲁⲕⲧⲱⲛⲕ", "قمت")]        // 29 Baramhat (29th commemoration)
    [InlineData(1741, 5, 29, "hast come", "ⲁⲕⲓ̀", "أتيت")]         // 29 Touba (excluded from 29th!)
    [InlineData(1741, 6, 29, "hast come", "ⲁⲕⲓ̀", "أتيت")]         // 29 Amsheer (excluded from 29th!)
    [InlineData(1741, 2, 15, "hast come", "ⲁⲕⲓ̀", "أتيت")]         // 15 Babah (ordinary)
    public async Task ChristAction_ResolvesAccuratelyAcrossCopticDates(
        int cYear, int cMonth, int cDay, string expectedEn, string expectedCop, string expectedAr)
    {
        var chunk = (await _library.GetChunkByIdAsync("euch-thanks-02"))!;
        var day = _cal.GetLiturgicalDayForCopticDate(new CopticDate(cYear, cMonth, cDay));

        var resolved = await _resolver.ResolveChunkAsync(chunk, day);
        var verse = resolved.Blocks[1];

        Assert.Contains(expectedEn, verse.En!);
        Assert.Contains(expectedCop, verse.Cop!);
        Assert.Contains(expectedAr, verse.Ar!);
        Assert.DoesNotContain("{{", verse.En!);
        Assert.DoesNotContain("{{", verse.Cop!);
        Assert.DoesNotContain("{{", verse.Ar!);

        var token = Assert.Single(resolved.ResolvedTokens);
        Assert.Equal("ChristAction", token.Key);
        Assert.Equal("Seasonal", token.Source);
        Assert.Equal(5, token.AvailableOptions.Count);
    }

    [Fact]
    public async Task ChristAction_ResolvesHasRisenOnOrthodoxEaster()
    {
        var chunk = (await _library.GetChunkByIdAsync("euch-thanks-02"))!;
        var easter2025 = _cal.GetLiturgicalDay(new DateOnly(2025, 4, 20));

        var resolved = await _resolver.ResolveChunkAsync(chunk, easter2025);
        Assert.Contains("has risen", resolved.Blocks[1].En!);
        Assert.Contains("قمت", resolved.Blocks[1].Ar!);
    }

    [Theory]
    [InlineData(2, 15, "seeds and the herbs")]
    [InlineData(5, 15, "air of heaven")]
    [InlineData(10, 15, "waters of the rivers")]
    public async Task SeasonalBlessing_ResolvesAllThreeAgriculturalPeriods(int cMonth, int cDay, string expectedPhrase)
    {
        var chunk = (await _library.GetChunkByIdAsync("euch-basil-seasons-01"))!;
        var day = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, cMonth, cDay));

        var resolved = await _resolver.ResolveChunkAsync(chunk, day);
        Assert.Contains(expectedPhrase, resolved.Blocks[0].En!);
    }

    [Fact]
    public async Task LiveOverride_TakesPrecedenceOverCalendarRule()
    {
        var chunk = (await _library.GetChunkByIdAsync("euch-thanks-02"))!;
        var ordinaryDay = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 2, 15));

        var overrides = new Dictionary<string, string> { ["ChristAction"] = "christ-risen" };
        var resolved = await _resolver.ResolveChunkAsync(chunk, ordinaryDay, overrides);

        Assert.Contains("has risen", resolved.Blocks[1].En!);
        Assert.Equal("Override", resolved.ResolvedTokens[0].Source);
        Assert.Equal("christ-risen", resolved.ResolvedTokens[0].SelectedOptionId);
    }

    [Fact]
    public async Task BlankOptionalClergyProfile_CollapsesCleanlyWithoutDanglingTokensOrSpaces()
    {
        await _varRepo.UpsertChurchProfileEntryAsync(new ChurchProfileEntry("BishopName", "", "", ""));
        var chunk = (await _library.GetChunkByIdAsync("euch-basil-fathers-01"))!;
        var day = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 2, 15));

        var resolved = await _resolver.ResolveChunkAsync(chunk, day);
        var en = resolved.Blocks[0].En!;

        Assert.Contains("Pope Abba Tawadros II", en);
        Assert.DoesNotContain("{{", en);
        Assert.DoesNotContain("  ", en);
        Assert.DoesNotContain(" .", en);
    }

    [Fact]
    public async Task ResolvedChunkAndProfileHttpEndpoints_WorkEndToEnd()
    {
        await using var app = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = _dbPath
                })));

        using var client = app.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Test Admin" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // Update BishopName via PUT /api/profile
        var putResp = await client.PutAsJsonAsync("/api/profile", new[]
        {
            new ChurchProfileEntry("BishopName", "Bishop Abba David", "Ⲁⲃⲃⲁ Ⲇⲁⲩⲓⲇ", "الأنبا ديفيد")
        });
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        // Fetch resolved chunk on Nativity
        var resp = await client.GetAsync("/api/chunks/euch-thanks-02/resolved?copticDate=1741-04-29");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        var verseEn = json.GetProperty("chunk").GetProperty("blocks")[1].GetProperty("en").GetString();
        Assert.Contains("was born", verseEn!);

        // Verify updating BishopName immediately resolves inside live state without editing chunks
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/admin/live/navigate", new { chunkId = "euch-basil-fathers-01" })).StatusCode);
        var liveBefore = await client.GetFromJsonAsync<JsonElement>("/api/live");
        Assert.Contains("Bishop Abba David", liveBefore.GetProperty("chunk").GetProperty("blocks")[0].GetProperty("en").GetString()!);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/profile", new[]
        {
            new ChurchProfileEntry("BishopName", "Metropolitan Abba Serapion", "Ⲁⲃⲃⲁ Ⲥⲉⲣⲁⲡⲓⲱⲛ", "الأنبا سيرابيون")
        })).StatusCode);

        var liveAfter = await client.GetFromJsonAsync<JsonElement>("/api/live");
        Assert.Contains("Metropolitan Abba Serapion", liveAfter.GetProperty("chunk").GetProperty("blocks")[0].GetProperty("en").GetString()!);
        Assert.True(liveAfter.GetProperty("revision").GetInt32() > liveBefore.GetProperty("revision").GetInt32());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var p = _dbPath + suffix;
            if (File.Exists(p))
            {
                try { File.Delete(p); } catch { }
            }
        }
    }
}
