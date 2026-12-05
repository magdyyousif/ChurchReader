using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Search;
using ChurchReader.Server.Data.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class LiturgicalRuleEvaluatorTests : IDisposable
{
    private readonly CopticCalendarService _cal = new();
    private readonly LiturgicalRuleEvaluator _eval = new();
    private readonly string _dbPath;

    public LiturgicalRuleEvaluatorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-rules-{Guid.NewGuid():N}.db");
    }

    [Fact]
    public void Evaluate_HandlesFixedDateYearWrapRanges29thExclusionsAndPaschaOffsets()
    {
        var nativity = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 4, 29)); // 29 Kiahk
        var watersDay = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 1, 15)); // 15 Tout
        var touba29 = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 5, 29));   // 29 Touba (excluded!)
        var baramhat29 = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 7, 29)); // 29 Baramhat
        var pascha2025 = _cal.GetLiturgicalDay(new DateOnly(2025, 4, 20)); // Easter 2025

        // Year-wrapping Coptic range (12 Baouna -> 9 Babah)
        var watersRule = "{\"matchMode\":\"any\",\"rules\":[{\"copticRange\":{\"from\":\"10-12\",\"to\":\"02-09\"}}],\"priority\":50}";
        Assert.True(_eval.Evaluate(watersRule, watersDay).Matches);
        Assert.False(_eval.Evaluate(watersRule, nativity).Matches);

        // 29th of month excluding Touba (5) & Amsheer (6)
        var day29Rule = "{\"matchMode\":\"any\",\"rules\":[{\"copticDayOfMonth\":29,\"excludeMonths\":[5,6]}],\"priority\":80}";
        Assert.True(_eval.Evaluate(day29Rule, baramhat29).Matches);
        Assert.False(_eval.Evaluate(day29Rule, touba29).Matches);

        // Pascha offset range (0..39: Resurrection -> Ascension)
        var holy50Rule = "{\"matchMode\":\"any\",\"rules\":[{\"paschaOffsetRange\":{\"min\":0,\"max\":39}}],\"priority\":80}";
        Assert.True(_eval.Evaluate(holy50Rule, pascha2025).Matches);
        Assert.True(_eval.Evaluate(holy50Rule, _cal.GetLiturgicalDay(new DateOnly(2025, 4, 20).AddDays(39))).Matches);
        Assert.False(_eval.Evaluate(holy50Rule, _cal.GetLiturgicalDay(new DateOnly(2025, 4, 20).AddDays(40))).Matches);

        // Compound matchMode "all" + tune + serviceType
        var compoundRule = "{\"matchMode\":\"all\",\"rules\":[{\"seasons\":[\"GreatLent\"]},{\"daysOfWeek\":[\"Sunday\"],\"tune\":\"Adam\",\"serviceTypes\":[\"Liturgy\"]}]}";
        var lentSunday = _cal.GetLiturgicalDay(new DateOnly(2025, 4, 20).AddDays(-35)); // Prodigal Son Sunday
        Assert.True(_eval.Evaluate(compoundRule, lentSunday, "Liturgy").Matches);
        Assert.False(_eval.Evaluate(compoundRule, lentSunday, "Vespers").Matches);
    }

    [Fact]
    public async Task TocService_SelectsRightSeasonalSlotVariantsWhileKeepingCanonicalOrder()
    {
        var factory = new SqliteConnectionFactory(_dbPath);
        new DatabaseMigrator(factory).Migrate();
        var library = new LibraryRepository(factory);
        var search = new SearchRepository(factory);
        var seeder = new SampleLibrarySeeder(new BookImportExportService(factory, search), new LiveStateRepository(factory));
        await seeder.SeedAsync();

        var tocSvc = new TocService(library, _eval);

        // 1. 15 Babah (Annual) -> Annual Gospel Response selected
        var annualDay = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 2, 15));
        var annualToc = await tocSvc.GetEvaluatedTocAsync("euchologion", annualDay);
        Assert.NotNull(annualToc);
        var vespersAnnual = annualToc!.Sections.Single(s => s.Id == "svc-vespers");
        Assert.Equal("sec-thanksgiving", vespersAnnual.Children[0].Id);
        Assert.Equal("sec-incense-silent", vespersAnnual.Children[1].Id);
        var slotAnnual = vespersAnnual.Children.Where(c => c.SlotKey == "vespers.gospel-response").ToList();
        Assert.Equal(3, slotAnnual.Count);
        Assert.True(slotAnnual.Single(c => c.Id == "sec-gospel-annual").IsSelectedForSlot);
        Assert.False(slotAnnual.Single(c => c.Id == "sec-gospel-nativity").IsSelectedForSlot);
        Assert.False(slotAnnual.Single(c => c.Id == "sec-gospel-lent").IsSelectedForSlot);

        // 2. 29 Kiahk (Nativity) -> Nativity Gospel Response selected
        var nativityDay = _cal.GetLiturgicalDayForCopticDate(new CopticDate(1741, 4, 29));
        var nativityToc = await tocSvc.GetEvaluatedTocAsync("euchologion", nativityDay);
        var slotNativity = nativityToc!.Sections.Single(s => s.Id == "svc-vespers")
            .Children.Where(c => c.SlotKey == "vespers.gospel-response").ToList();
        Assert.True(slotNativity.Single(c => c.Id == "sec-gospel-nativity").IsSelectedForSlot);
        Assert.False(slotNativity.Single(c => c.Id == "sec-gospel-annual").IsSelectedForSlot);

        // 3. Great Lent -> Great Lent Gospel Response selected
        var lentDay = _cal.GetLiturgicalDay(new DateOnly(2025, 4, 20).AddDays(-28)); // Samaritan Woman Sunday
        var lentToc = await tocSvc.GetEvaluatedTocAsync("euchologion", lentDay);
        var slotLent = lentToc!.Sections.Single(s => s.Id == "svc-vespers")
            .Children.Where(c => c.SlotKey == "vespers.gospel-response").ToList();
        Assert.True(slotLent.Single(c => c.Id == "sec-gospel-lent").IsSelectedForSlot);
        Assert.False(slotLent.Single(c => c.Id == "sec-gospel-nativity").IsSelectedForSlot);
    }

    [Fact]
    public async Task TodayReadingsAndTocHttpEndpoints_MatchActiveCopticDate()
    {
        await using var app = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = _dbPath,
                    ["ChurchReader:SeedOnStartup"] = "true"
                })));

        using var client = app.CreateClient();

        // Check Today's Readings for 29 Kiahk -> returns Nativity Gospel reading from Katameros
        var readingsResp = await client.GetAsync("/api/calendar/today-readings?copticDate=1741-04-29");
        Assert.Equal(HttpStatusCode.OK, readingsResp.StatusCode);
        var readingsJson = await readingsResp.Content.ReadFromJsonAsync<JsonElement>();
        var readings = readingsJson.GetProperty("readings");
        Assert.Equal(1, readings.GetArrayLength());
        Assert.Equal("kat-04-29", readings[0].GetProperty("section").GetProperty("id").GetString());

        // Check TOC HTTP endpoint for Nativity
        var tocResp = await client.GetAsync("/api/books/euchologion/toc?copticDate=1741-04-29");
        Assert.Equal(HttpStatusCode.OK, tocResp.StatusCode);
        var tocJson = await tocResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("euchologion", tocJson.GetProperty("book").GetProperty("id").GetString());
        Assert.Equal("NativityFeast", tocJson.GetProperty("liturgicalDay").GetProperty("primarySeason").GetString());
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
