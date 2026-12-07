using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class ChurchSeasonIntegrationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-seasons-{Guid.NewGuid():N}.db");

    [Fact]
    public void CopticCalendarService_IdentifiesAnnualAndMinorMajorFeastsAccurately()
    {
        var cal = new CopticCalendarService();

        // 15 Babah 1741 (Oct 25, 2024) must be strictly Annual, never ApostlesFast
        var babah15 = cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 2, 15));
        Assert.Equal("Annual", babah15.PrimarySeason);
        Assert.DoesNotContain("ApostlesFast", babah15.ActiveSeasons);

        // 6 Touba = Circumcision + NativityFeast
        var circumcision = cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 5, 6));
        Assert.Contains("Circumcision", circumcision.ActiveSeasons);

        // 13 Touba = WeddingOfCana
        var cana = cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 5, 13));
        Assert.Contains("WeddingOfCana", cana.ActiveSeasons);

        // 29 Baramhat = Annunciation
        var annunciation = cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 7, 29));
        Assert.Contains("Annunciation", annunciation.ActiveSeasons);

        // 13 Mesra = Transfiguration + StMaryFast
        var transfig = cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 12, 13));
        Assert.Contains("Transfiguration", transfig.ActiveSeasons);
        Assert.Contains("StMaryFast", transfig.ActiveSeasons);

        // Season override expands implied seasons (Resurrection -> Resurrection + Holy50Days)
        var overridden = cal.ApplySeasonOverride(babah15, "Resurrection");
        Assert.Equal("Resurrection", overridden.PrimarySeason);
        Assert.Contains("Resurrection", overridden.ActiveSeasons);
        Assert.Contains("Holy50Days", overridden.ActiveSeasons);
    }

    [Fact]
    public async Task SeasonsCatalogEndpoint_ReturnsCanonicalSeasonsAndAgriculturalPeriods()
    {
        await using var app = CreateApp();
        using var client = app.CreateClient();

        var resp = await client.GetAsync("/api/calendar/seasons");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var seasons = doc.RootElement.GetProperty("seasons");
        var ag = doc.RootElement.GetProperty("agriculturalPeriods");

        Assert.True(seasons.GetArrayLength() >= 25);
        Assert.Equal(3, ag.GetArrayLength());

        var ids = seasons.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToHashSet();
        Assert.Contains("Annual", ids);
        Assert.Contains("GreatLent", ids);
        Assert.Contains("Holy50Days", ids);
        Assert.Contains("NativityFeast", ids);
        Assert.Contains("FeastOfTheCross", ids);
        Assert.Contains("Pentecost", ids);
    }

    [Fact]
    public async Task PlaylistAndBookNavigation_SkipsOutOfSeasonSectionsChunksAndSubtrees()
    {
        await using var app = CreateApp();
        using var admin = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Lead" })).StatusCode);

        // Import a book with:
        // - Common opening section (with 1 common chunk + 1 Nativity-only chunk + 1 Lent-only chunk)
        // - Seasonal parent section (GreatLent) with a rule-less child section (must inherit exclusion!)
        // - Optional seasonal-only slot (Nairouz vs Nativity) with NO Annual fallback
        // - Common closing section
        var pkg = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("season-test", "Season Test Book", null, null, "Liturgical", 50, ["en"]),
            Sections:
            [
                new SectionPackageDto("st-open", null, "Opening", null, null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("st-open-1", 10, "Open Common", "P", false, false, null, null, ["en"], [new ChunkBlock("verse", "P", false, "Common opening")]),
                    new ChunkPackageDto("st-open-nativity", 20, "Open Nativity", "C", false, true, "{\"seasons\":[\"NativityFeast\"]}", null, ["en"], [new ChunkBlock("verse", "C", false, "Born in Bethlehem")]),
                    new ChunkPackageDto("st-open-lent", 30, "Open Lent", "C", false, true, "{\"seasons\":[\"GreatLent\"]}", null, ["en"], [new ChunkBlock("verse", "C", false, "Fasted forty days")])
                ]),
                new SectionPackageDto("st-lent-parent", null, "Great Lent Parent", null, null, 20, null, "{\"seasons\":[\"GreatLent\"],\"priority\":20}", false, null, []),
                new SectionPackageDto("st-lent-child", "st-lent-parent", "Great Lent Child (inherits)", null, null, 21, null, null, false, null,
                [
                    new ChunkPackageDto("st-lent-child-1", 10, "Lent Child Prayer", "P", false, true, null, null, ["en"], [new ChunkBlock("verse", "P", false, "Great Lent child text")])
                ]),
                new SectionPackageDto("st-dox-nairouz", null, "Nairouz Doxology", null, null, 30, "slot:opt-dox", "{\"seasons\":[\"Nairouz\"],\"priority\":20}", false, null,
                [
                    new ChunkPackageDto("st-dox-nairouz-1", 10, "Nairouz Dox", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Bless the crown of the year")])
                ]),
                new SectionPackageDto("st-dox-nativity", null, "Nativity Doxology", null, null, 31, "slot:opt-dox", "{\"seasons\":[\"NativityFeast\"],\"priority\":30}", false, null,
                [
                    new ChunkPackageDto("st-dox-nativity-1", 10, "Nativity Dox", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Today the Virgin")])
                ]),
                new SectionPackageDto("st-close", null, "Closing", null, null, 40, null, null, false, null,
                [
                    new ChunkPackageDto("st-close-1", 10, "Closing Prayer", "P", false, false, null, null, ["en"], [new ChunkBlock("verse", "P", false, "Go in peace")])
                ])
            ]);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", pkg)).StatusCode);

        // 1. Annual Season Override -> Next from st-open-1 skips Nativity chunk, Lent chunk, Lent subtree, AND both optional doxologies straight to st-close-1!
        var annualCal = await (await admin.PostAsJsonAsync("/api/admin/live/calendar",
            new SetCalendarOverrideRequest(null, false, "Annual"))).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("Annual", annualCal!.SeasonOverride);
        Assert.Equal("Annual", annualCal.LiturgicalDay.PrimarySeason);

        var navAnnual = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("st-open-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-close-1", navAnnual!.NextChunkId);

        // 2. GreatLent Season Override -> Next goes st-open-1 -> st-open-lent -> st-lent-child-1 -> st-close-1
        await admin.PostAsJsonAsync("/api/admin/live/calendar", new SetCalendarOverrideRequest(null, false, "GreatLent"));
        var navLent1 = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("st-open-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-open-lent", navLent1!.NextChunkId);

        var navLent2 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-open-lent", navLent2!.Chunk!.Id);
        Assert.Equal("st-lent-child-1", navLent2.NextChunkId);

        var navLent3 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-lent-child-1", navLent3!.Chunk!.Id);
        Assert.Equal("st-close-1", navLent3.NextChunkId);

        // 3. Playlist containing ALL sections -> under NativityFeast override, Next visits ONLY Nativity-compatible items!
        var plResp = await admin.PostAsJsonAsync("/api/admin/playlists", new UpsertPlaylistRequest(
            Id: null,
            Name: "Full Seasonal Liturgy",
            Description: null,
            Items:
            [
                new UpsertPlaylistItemInput("st-open", false),
                new UpsertPlaylistItemInput("st-lent-parent", false),
                new UpsertPlaylistItemInput("st-dox-nairouz", false),
                new UpsertPlaylistItemInput("st-dox-nativity", false),
                new UpsertPlaylistItemInput("st-close", false)
            ]));
        var pl = await plResp.Content.ReadFromJsonAsync<PlaylistWithItems>();
        Assert.NotNull(pl);

        await admin.PostAsJsonAsync("/api/admin/live/calendar", new SetCalendarOverrideRequest(null, false, "NativityFeast"));
        var plStart = await (await admin.PostAsJsonAsync("/api/admin/live/playlist",
            new SetActivePlaylistRequest(pl!.Playlist.Id, JumpToStart: true))).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-open-1", plStart!.Chunk!.Id);
        Assert.Equal("st-open-nativity", plStart.NextChunkId);

        var pl2 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-open-nativity", pl2!.Chunk!.Id);
        Assert.Equal("st-dox-nativity-1", pl2.NextChunkId);

        var pl3 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("st-dox-nativity-1", pl3!.Chunk!.Id);
        Assert.Equal("st-close-1", pl3.NextChunkId);

        // 4. PUT /api/admin/sections/{id}/rule dynamically tags a section as Resurrection-only
        var ruleResp = await admin.PutAsJsonAsync("/api/admin/sections/st-close/rule",
            new SetSectionRuleRequest("{\"seasons\":[\"Resurrection\"]}"));
        Assert.Equal(HttpStatusCode.OK, ruleResp.StatusCode);

        // Under NativityFeast, st-close is now excluded so st-dox-nativity-1 has no NextChunkId!
        var liveAfterRule = await admin.GetFromJsonAsync<LiveStatePayload>("/api/live");
        Assert.Null(liveAfterRule!.NextChunkId);
    }

    private WebApplicationFactory<Program> CreateApp() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = _dbPath,
                    ["ChurchReader:AdminPin"] = "1234",
                    ["ChurchReader:SeedOnStartup"] = "true"
                })));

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
