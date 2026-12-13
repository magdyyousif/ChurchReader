using System.Net;
using System.Net.Http.Json;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class DayOfWeekNavigationTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-dow-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task DayOfWeekOverride_FiltersBookNextPrevByWeekdayAndAdamWatosTune()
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
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Deacon" })).StatusCode);

        var pkg = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("kiahk-psalmody", "The Holy Psalmody of Kiahk", "الأبصلمودية الكيهكية", null, "Liturgical", 30, ["en", "cop", "ar"]),
            Sections:
            [
                new SectionPackageDto("kp-open", null, "First Canticle", null, null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("kp-open-1", 10, "First Canticle", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Then sang Moses")])
                ]),
                new SectionPackageDto("kp-mon", null, "Monday's Theotokia", null, null, 20, null, "{\"daysOfWeek\":[\"Monday\"],\"priority\":30}", false, null,
                [
                    new ChunkPackageDto("kp-mon-1", 10, "Monday Theotokia", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "The Lord desired to free Adam")])
                ]),
                new SectionPackageDto("kp-fri", null, "Friday's Theotokia", null, null, 30, null, "{\"daysOfWeek\":[\"Friday\"],\"priority\":30}", false, null,
                [
                    new ChunkPackageDto("kp-fri-1", 10, "Friday Theotokia", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Blessed are you O Mary")])
                ]),
                new SectionPackageDto("kp-watos-end", null, "Conclusion of the Watos Theotokia", null, null, 40, null, "{\"tune\":\"Watos\",\"priority\":20}", false, null,
                [
                    new ChunkPackageDto("kp-watos-1", 10, "Watos Conclusion", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "O King of peace (Watos)")])
                ]),
                new SectionPackageDto("kp-adam-end", null, "Conclusion of the Adam Theotokia", null, null, 50, null, "{\"tune\":\"Adam\",\"priority\":20}", false, null,
                [
                    new ChunkPackageDto("kp-adam-1", 10, "Adam Conclusion", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Rejoice O Mary (Adam)")])
                ]),
                new SectionPackageDto("kp-close", null, "Ending of Midnight Praising", null, null, 60, null, null, false, null,
                [
                    new ChunkPackageDto("kp-close-1", 10, "Ending", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Have mercy upon us O God")])
                ])
            ]);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", pkg)).StatusCode);

        // 1. Override Day of Week -> Monday (Adam tune): visits kp-open-1 -> kp-mon-1 -> kp-adam-1 -> kp-close-1
        var monCal = await (await admin.PostAsJsonAsync("/api/admin/live/calendar",
            new SetCalendarOverrideRequest(null, false, null, "Monday"))).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("Monday", monCal!.DayOfWeekOverride);
        Assert.Equal(DayOfWeek.Monday, monCal.LiturgicalDay.DayOfWeek);
        Assert.Equal("Adam", monCal.LiturgicalDay.Tune);

        var s1 = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("kp-open-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kp-mon-1", s1!.NextChunkId);

        var s2 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kp-mon-1", s2!.Chunk!.Id);
        Assert.Equal("kp-adam-1", s2.NextChunkId);

        var s3 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kp-adam-1", s3!.Chunk!.Id);
        Assert.Equal("kp-close-1", s3.NextChunkId);

        // 2. Switch Day of Week -> Friday (Watos tune): visits kp-open-1 -> kp-fri-1 -> kp-watos-1 -> kp-close-1
        var friCal = await (await admin.PostAsJsonAsync("/api/admin/live/calendar",
            new SetCalendarOverrideRequest(null, false, null, "Friday"))).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("Friday", friCal!.DayOfWeekOverride);
        Assert.Equal(DayOfWeek.Friday, friCal.LiturgicalDay.DayOfWeek);
        Assert.Equal("Watos", friCal.LiturgicalDay.Tune);

        var f1 = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("kp-open-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kp-fri-1", f1!.NextChunkId);

        var f2 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kp-fri-1", f2!.Chunk!.Id);
        Assert.Equal("kp-watos-1", f2.NextChunkId);

        var f3 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kp-watos-1", f3!.Chunk!.Id);
        Assert.Equal("kp-close-1", f3.NextChunkId);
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
