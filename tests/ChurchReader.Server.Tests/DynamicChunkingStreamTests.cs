using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class DynamicChunkingStreamTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-dyn-{Guid.NewGuid():N}.db");
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SectionStream_PreservesMultiRoleAlternation_FiltersHiddenBlocks_AndSlicesActiveWindow()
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

        // Multi-role Thanksgiving Prayer section (P -> D -> P -> C -> P) + rubric + silent prayer + off-season chunk
        var book = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("euchologion", "The Holy Euchologion", null, null, "Liturgical", 10, ["en", "ar"]),
            Sections:
            [
                new SectionPackageDto("sec-thanks", null, "Prayer of Thanksgiving", "صلاة الشكر", null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("th-1", 10, "Thanks 1", "P", false, false, null, null, ["en", "ar"],
                    [
                        new ChunkBlock("rubric", null, false, "The priest stands facing East."),
                        new ChunkBlock("verse", "P", false, "Let us give thanks to the beneficent and merciful God.", null, "فلنشكر صانع الخيرات."),
                        new ChunkBlock("verse", "D", false, "Pray.", null, "صلوا.")
                    ]),
                    new ChunkPackageDto("th-silent", 15, "Silent Priest", "P", true, false, null, null, ["en", "ar"],
                    [
                        new ChunkBlock("verse", "P", true, "Inaudible prayer of the priest.", null, "صلاة سرية.")
                    ]),
                    new ChunkPackageDto("th-offseason", 18, "Pascha Only", "P", false, true, "{\"seasons\":[\"HolyFiftyDays\"]}", null, ["en", "ar"],
                    [
                        new ChunkBlock("verse", "P", false, "Christ is risen from the dead.", null, "المسيح قام.")
                    ]),
                    new ChunkPackageDto("th-2", 20, "Thanks 2", "C", false, false, null, null, ["en", "ar"],
                    [
                        new ChunkBlock("verse", "C", false, "Lord have mercy.", null, "يا رب ارحم."),
                        new ChunkBlock("verse", "P", false, "O Master, Lord God the Pantocrator.", null, "أيها السيد الرب الإله ضابط الكل.")
                    ])
                ]),
                new SectionPackageDto("sec-psalm50", null, "Psalm 50", "المزمور الخمسون", null, 20, null, null, false, null,
                [
                    new ChunkPackageDto("ps-1", 10, "Psalm 50", "C", false, false, null, null, ["en", "ar"],
                    [
                        new ChunkBlock("verse", "C", false, "Have mercy upon me, O God.", null, "ارحمني يا الله.")
                    ])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", book)).StatusCode);

        // Set Kiahk date so Pascha-only chunk is out-of-season
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/live/calendar",
            new SetCalendarOverrideRequest("1743-04-04", false, "Kiahk", "Sunday"))).StatusCode);

        // 1. Default stream: instructions hidden, silent prayers hidden, off-season excluded -> 4 multi-role blocks: P, D, C, P
        var stream = await admin.GetFromJsonAsync<SectionBlockStreamResponse>("/api/sections/sec-thanks/stream", JsonOpts);
        Assert.NotNull(stream);
        Assert.Equal(["en", "ar"], stream!.Columns);
        Assert.Equal(4, stream.Blocks.Count);
        Assert.Equal(["P", "D", "C", "P"], stream.Blocks.Select(b => b.Block.Speaker).ToList());
        Assert.Equal("sec-psalm50", stream.NextSectionId);
        Assert.Equal("ps-1", stream.NextSectionFirstChunkId);
        Assert.Equal("Psalm 50", stream.NextSectionTitleEn);

        // 2. Push dynamic window Page 1/2: blocks [0..1] (Priest + Deacon together on one dynamic screen!)
        var page1 = await (await admin.PostAsJsonAsync("/api/admin/live/window",
            new SetLiveWindowRequest("sec-thanks", 0, 1, 0, 2, "th-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.NotNull(page1?.ActiveWindow);
        Assert.Equal(0, page1!.ActiveWindow!.StartBlockIndex);
        Assert.Equal(1, page1.ActiveWindow.EndBlockIndex);
        Assert.Equal(2, page1.Chunk!.Blocks.Count);
        Assert.Equal(["P", "D"], page1.Chunk.Blocks.Select(b => b.Speaker).ToList());
        Assert.Contains("Page 1/2", page1.Chunk.Label);
        // Next preview shows block [2] (Congregation: Lord have mercy.) inside the same section!
        Assert.Equal("Lord have mercy.", page1.NextChunkPreview?.FirstLineEn);

        // 3. Push dynamic window Page 2/2: blocks [2..3] (Congregation + Priest)
        var page2 = await (await admin.PostAsJsonAsync("/api/admin/live/window",
            new SetLiveWindowRequest("sec-thanks", 2, 3, 1, 2, "th-2")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal(2, page2!.Chunk!.Blocks.Count);
        Assert.Equal(["C", "P"], page2.Chunk.Blocks.Select(b => b.Speaker).ToList());
        // End of section: NextChunkPreview seamlessly previews next section (Psalm 50)!
        Assert.Equal("Psalm 50", page2.NextChunkPreview?.SectionTitleEn);
        Assert.Equal("Have mercy upon me, O God.", page2.NextChunkPreview?.FirstLineEn);

        // 4. Turning on Silent Prayers & Instructions expands the continuous stream to include rubric + silent prayer!
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/live/silent-prayers", new SetSilentPrayersRequest(true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/live/instructions", new SetInstructionsRequest(true))).StatusCode);
        var expanded = await admin.GetFromJsonAsync<SectionBlockStreamResponse>("/api/sections/sec-thanks/stream", JsonOpts);
        Assert.Equal(6, expanded!.Blocks.Count);
        Assert.Equal("rubric", expanded.Blocks[0].Block.Type);
        Assert.True(expanded.Blocks[3].IsInaudible);

        // 5. Navigating to a fixed chunk clears ActiveWindow cleanly
        var fixedNav = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("ps-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Null(fixedNav!.ActiveWindow);
        Assert.Equal("ps-1", fixedNav.Chunk!.Id);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { /* ignore */ }
        }
    }
}
