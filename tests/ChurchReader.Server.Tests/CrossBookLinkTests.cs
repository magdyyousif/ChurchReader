using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class CrossBookLinkTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-xref-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task CrossBookLinks_ResolveParentSectionsAndDynamicBookTodayTargets()
    {
        await using var app = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = _dbPath,
                    ["ChurchReader:AdminPin"] = "1234",
                    ["ChurchReader:SeedOnStartup"] = "false"
                })));

        using var admin = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Lead" })).StatusCode);

        // 1. Import Agpeya with parent section ("agpeya-the-third-hour") whose chunks live in child section
        var agpeya = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("agpeya", "The Agpeya (Book of Hours)", null, null, "Liturgical", 15, ["en"]),
            Sections:
            [
                new SectionPackageDto("agpeya-the-third-hour", null, "The Third Hour", "الساعة الثالثة", null, 10, null, null, false, null, []),
                new SectionPackageDto("agpeya-3rd-psalm19", "agpeya-the-third-hour", "Psalm 19", null, null, 20, null, null, false, null,
                [
                    new ChunkPackageDto("agpeya-3rd-p19-01", 10, "Psalm 19", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "May the Lord hear you")])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", agpeya)).StatusCode);

        // 2. Import Synaxarium with Coptic date 04-04
        var synax = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("synaxarium", "The Coptic Synaxarium", null, null, "DailyReadings", 25, ["en"]),
            Sections:
            [
                new SectionPackageDto("synax-m04", null, "Month of Kiahk", null, null, 10, null, null, false, null, []),
                new SectionPackageDto("synax-04-04", "synax-m04", "4 Kiahk — St. Andrew", null, null, 20, null, "{\"copticDate\":\"04-04\",\"priority\":100}", false, null,
                [
                    new ChunkPackageDto("synax-04-04-001", 10, "4 Kiahk", "R", false, true, "{\"copticDate\":\"04-04\",\"priority\":100}", null, ["en"], [new ChunkBlock("verse", "R", false, "Martyrdom of St. Andrew")])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", synax)).StatusCode);

        // 3. Import Euchologion chunk linking to BOTH Agpeya 3rd Hour (parent section) AND book:synaxarium
        var euch = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("euchologion", "The Holy Euchologion", null, null, "Liturgical", 10, ["en"]),
            Sections:
            [
                new SectionPackageDto("basil-prep", null, "Offering of the Lamb", null, null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("basil-prep-01", 10, "Preparation", "P", false, false, null, null, ["en"],
                    [
                        new ChunkBlock("verse", "P", false, "Prepare the Lamb"),
                        new ChunkBlock("cross_ref", null, false, "Agpeya 3rd Hour", CrossRefSectionId: "agpeya-the-third-hour"),
                        new ChunkBlock("cross_ref", null, false, "Today's Synaxarium", CrossRefSectionId: "book:synaxarium")
                    ])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", euch)).StatusCode);

        // Set date to 4 Kiahk 1743
        await admin.PostAsJsonAsync("/api/admin/live/calendar", new SetCalendarOverrideRequest("1743-04-04", false));

        // Navigate to basil-prep-01 -> LiveStatePayload.CrossRefs returns human-readable Book + Section titles
        var live = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("basil-prep-01")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();

        Assert.NotNull(live!.CrossRefs);
        Assert.Equal(2, live.CrossRefs!.Count);
        Assert.Contains(live.CrossRefs, r => r.SectionId == "agpeya-the-third-hour" && r.BookTitleEn == "The Agpeya (Book of Hours)" && r.SectionTitleEn == "The Third Hour");
        Assert.Contains(live.CrossRefs, r => r.SectionId == "book:synaxarium" && r.BookTitleEn == "The Coptic Synaxarium" && r.SectionTitleEn.Contains("4 Kiahk"));

        // GET /api/sections/agpeya-the-third-hour/first-chunk recursively finds child chunk agpeya-3rd-p19-01!
        var firstAgpeya = await admin.GetFromJsonAsync<JsonElement>("/api/sections/agpeya-the-third-hour/first-chunk");
        Assert.Equal("agpeya-3rd-p19-01", firstAgpeya.GetProperty("chunkId").GetString());

        // GET /api/sections/book:synaxarium/first-chunk dynamically resolves today's 4 Kiahk chunk!
        var firstSynax = await admin.GetFromJsonAsync<JsonElement>("/api/sections/book:synaxarium/first-chunk");
        Assert.Equal("synax-04-04-001", firstSynax.GetProperty("chunkId").GetString());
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
