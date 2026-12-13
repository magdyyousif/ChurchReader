using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class SkipSectionTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-skipsec-{Guid.NewGuid():N}.db");
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task LiveNextAndPrevSection_AndPersistentSectionSkip_WorkAcrossBookAndPlaylistFlows()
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

        // Book with 3 top sections: Prayer of Thanksgiving (2 chunks), Parent Group -> Child Psalm 50 (2 chunks), Creed (2 chunks)
        var book = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("euchologion", "The Holy Euchologion", null, null, "Liturgical", 10, ["en"]),
            Sections:
            [
                new SectionPackageDto("sec-thanks", null, "Prayer of Thanksgiving", null, null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("th-1", 10, "Thanks 1", "P", false, false, null, null, ["en"], [new ChunkBlock("verse", "P", false, "Let us give thanks.")]),
                    new ChunkPackageDto("th-2", 20, "Thanks 2", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Lord have mercy.")])
                ]),
                new SectionPackageDto("sec-psalms-group", null, "Psalms Group", null, null, 20, null, null, false, null, []),
                new SectionPackageDto("sec-psalm50", "sec-psalms-group", "Psalm 50", null, null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("ps-1", 10, "Psalm 50:1", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Have mercy upon me, O God.")]),
                    new ChunkPackageDto("ps-2", 20, "Psalm 50:2", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Create in me a clean heart.")])
                ]),
                new SectionPackageDto("sec-creed", null, "Orthodox Creed", null, null, 30, null, null, false, null,
                [
                    new ChunkPackageDto("cr-1", 10, "Creed 1", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Truly we believe in one God.")]),
                    new ChunkPackageDto("cr-2", 20, "Creed 2", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, "Amen.")])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", book)).StatusCode);

        // 1. Start at th-1; next-section skips th-2 directly to ps-1!
        var start = await (await admin.PostAsJsonAsync("/api/admin/live/start-book", new StartBookFlowRequest("euchologion")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal("th-1", start!.Chunk!.Id);
        Assert.Equal("ps-1", start.NextSectionFirstChunkId);
        Assert.Equal("Psalm 50", start.NextSectionTitleEn);
        Assert.Null(start.PrevSectionFirstChunkId);

        var afterSkip = await (await admin.PostAsync("/api/admin/live/next-section", null))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal("ps-1", afterSkip!.Chunk!.Id);
        Assert.Equal("th-1", afterSkip.PrevSectionFirstChunkId);
        Assert.Equal("cr-1", afterSkip.NextSectionFirstChunkId);
        Assert.Equal("Orthodox Creed", afterSkip.NextSectionTitleEn);

        // Move to ps-2 then prev-section -> lands on FIRST chunk of Prayer of Thanksgiving (th-1)
        var atPs2 = await (await admin.PostAsync("/api/admin/live/next", null))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal("ps-2", atPs2!.Chunk!.Id);
        var backToPrevSec = await (await admin.PostAsync("/api/admin/live/prev-section", null))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal("th-1", backToPrevSec!.Chunk!.Id);

        // 2. Persist skip on parent section "sec-psalms-group" -> hides child "Psalm 50" from Next/Prev & Next Section!
        var skipResp = await admin.PutAsJsonAsync("/api/admin/sections/sec-psalms-group/skip", new SetSectionSkipRequest(true));
        Assert.Equal(HttpStatusCode.OK, skipResp.StatusCode);

        // TOC reflects IsSkipped = true
        var toc = await admin.GetFromJsonAsync<EvaluatedBookToc>("/api/books/euchologion/toc", JsonOpts);
        Assert.True(toc!.Sections.Single(s => s.Id == "sec-psalms-group").IsSkipped);

        // Walk book flow end-to-end: Psalm 50 is completely skipped!
        var restart = await (await admin.PostAsJsonAsync("/api/admin/live/start-book", new StartBookFlowRequest("euchologion")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal(4, restart!.FlowTotal);
        Assert.Equal("cr-1", restart.NextSectionFirstChunkId);
        Assert.Equal("Orthodox Creed", restart.NextSectionTitleEn);

        var visited = new List<string> { restart.Chunk!.Id };
        var cur = restart;
        while (!string.IsNullOrEmpty(cur!.NextChunkId))
        {
            cur = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
            visited.Add(cur!.Chunk!.Id);
        }
        Assert.Equal(["th-1", "th-2", "cr-1", "cr-2"], visited);

        // 3. Playlist also honors Section.IsSkipped on leaf sections
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/sections/sec-psalms-group/skip", new SetSectionSkipRequest(false))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/sections/sec-psalm50/skip", new SetSectionSkipRequest(true))).StatusCode);

        var createdPl = await (await admin.PostAsJsonAsync("/api/admin/playlists", new UpsertPlaylistRequest(
            Id: "pl-test-skip",
            Name: "Test Liturgy",
            Description: null,
            Items:
            [
                new UpsertPlaylistItemInput("sec-thanks", false),
                new UpsertPlaylistItemInput("sec-psalm50", false),
                new UpsertPlaylistItemInput("sec-creed", false)
            ]))).Content.ReadFromJsonAsync<PlaylistWithItems>(JsonOpts);

        var plLive = await (await admin.PostAsJsonAsync("/api/admin/live/playlist",
            new SetActivePlaylistRequest(createdPl!.Playlist.Id, JumpToStart: true)))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal("th-1", plLive!.Chunk!.Id);
        Assert.Equal("cr-1", plLive.NextSectionFirstChunkId);

        // Unskip sec-psalm50 -> returns immediately to playlist next-section
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/sections/sec-psalm50/skip", new SetSectionSkipRequest(false))).StatusCode);
        var restored = await admin.GetFromJsonAsync<LiveStatePayload>("/api/live", JsonOpts);
        Assert.Equal("ps-1", restored!.NextSectionFirstChunkId);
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
