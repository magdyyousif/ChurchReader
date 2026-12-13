using System.Net;
using System.Net.Http.Json;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class EndToEndBookFlowTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-flow-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task StartBookFlow_WalksEndToEndForPsalmodyByWeekdayAndSynaxariumByCopticDate()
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

        // 1. Import Kiahk Psalmody (Common + Monday + Sunday + Watos + Adam + Ending)
        var psalmody = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("kiahk-psalmody", "The Holy Psalmody of Kiahk", null, null, "Liturgical", 18, ["en"]),
            Sections:
            [
                new SectionPackageDto("kp-1", null, "First Canticle", null, null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("kp-1-1", 10, "Canticle 1", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Sing to the Lord")])
                ]),
                new SectionPackageDto("kp-mon", null, "Monday Theotokia", null, null, 20, null, "{\"daysOfWeek\":[\"Monday\"]}", false, null,
                [
                    new ChunkPackageDto("kp-mon-1", 10, "Mon", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Monday prayer")])
                ]),
                new SectionPackageDto("kp-sun", null, "Sunday Theotokia", null, null, 30, null, "{\"daysOfWeek\":[\"Sunday\"]}", false, null,
                [
                    new ChunkPackageDto("kp-sun-1", 10, "Sun 1", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Sunday part 1")]),
                    new ChunkPackageDto("kp-sun-2", 20, "Sun 2", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Sunday part 2")])
                ]),
                new SectionPackageDto("kp-watos", null, "Watos Conclusion", null, null, 40, null, "{\"tune\":\"Watos\"}", false, null,
                [
                    new ChunkPackageDto("kp-watos-1", 10, "Watos", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Watos")])
                ]),
                new SectionPackageDto("kp-adam", null, "Adam Conclusion", null, null, 50, null, "{\"tune\":\"Adam\"}", false, null,
                [
                    new ChunkPackageDto("kp-adam-1", 10, "Adam", "C", false, true, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Adam")])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", psalmody)).StatusCode);

        // 2. Import Synaxarium with 4 Kiahk (2 chunks) and 5 Kiahk (1 chunk)
        var synax = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("synaxarium", "The Coptic Synaxarium", null, null, "DailyReadings", 25, ["en"]),
            Sections:
            [
                new SectionPackageDto("synax-m04", null, "Month of Kiahk", null, null, 10, null, null, false, null, []),
                new SectionPackageDto("synax-04-04", "synax-m04", "4 Kiahk — St. Andrew", null, null, 20, null, "{\"copticDate\":\"04-04\",\"priority\":100}", false, null,
                [
                    new ChunkPackageDto("synax-04-04-001", 10, "Story 1", "R", false, true, "{\"copticDate\":\"04-04\",\"priority\":100}", null, ["en"], [new ChunkBlock("verse", "R", false, "Part 1 of 4 Kiahk")]),
                    new ChunkPackageDto("synax-04-04-002", 20, "Story 2", "R", false, true, "{\"copticDate\":\"04-04\",\"priority\":100}", null, ["en"], [new ChunkBlock("verse", "R", false, "Part 2 of 4 Kiahk")])
                ]),
                new SectionPackageDto("synax-04-05", "synax-m04", "5 Kiahk — Prophet Nahum", null, null, 30, null, "{\"copticDate\":\"04-05\",\"priority\":100}", false, null,
                [
                    new ChunkPackageDto("synax-04-05-001", 10, "5 Kiahk", "R", false, true, "{\"copticDate\":\"04-05\",\"priority\":100}", null, ["en"], [new ChunkBlock("verse", "R", false, "5 Kiahk story")])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", synax)).StatusCode);

        // Set Sunday, 4 Kiahk 1743
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/live/calendar",
            new SetCalendarOverrideRequest("1743-04-04", false, null, "Sunday"))).StatusCode);

        // A. Walk Kiahk Psalmody end-to-end on Sunday (Adam): kp-1-1 -> kp-sun-1 -> kp-sun-2 -> kp-adam-1 (4 slides total)
        var startP = await (await admin.PostAsJsonAsync("/api/admin/live/start-book", new StartBookFlowRequest("kiahk-psalmody")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal(1, startP!.FlowPosition);
        Assert.Equal(4, startP.FlowTotal);

        var visitedPsalmody = new List<string> { startP.Chunk!.Id };
        var cur = startP;
        while (!string.IsNullOrEmpty(cur!.NextChunkId))
        {
            cur = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
            visitedPsalmody.Add(cur!.Chunk!.Id);
        }
        Assert.Equal(["kp-1-1", "kp-sun-1", "kp-sun-2", "kp-adam-1"], visitedPsalmody);
        Assert.Equal(4, cur!.FlowPosition);

        // B. Walk Synaxarium end-to-end on 4 Kiahk: synax-04-04-001 -> synax-04-04-002 (stops before 5 Kiahk!)
        var startS = await (await admin.PostAsJsonAsync("/api/admin/live/start-book", new StartBookFlowRequest("synaxarium")))
            .Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal(1, startS!.FlowPosition);
        Assert.Equal(2, startS.FlowTotal);

        var visitedSynax = new List<string> { startS.Chunk!.Id };
        cur = startS;
        while (!string.IsNullOrEmpty(cur!.NextChunkId))
        {
            cur = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
            visitedSynax.Add(cur!.Chunk!.Id);
        }
        Assert.Equal(["synax-04-04-001", "synax-04-04-002"], visitedSynax);
        Assert.Equal(2, cur!.FlowPosition);
        Assert.Null(cur.NextChunkId);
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
