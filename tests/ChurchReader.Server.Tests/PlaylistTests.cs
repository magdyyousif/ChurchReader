using System.Net;
using System.Net.Http.Json;
using ChurchReader.Server.Data;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class PlaylistTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-pl-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task ActivePlaylist_FlowsStrictlyThroughNonSkippedSectionsAcrossBooks()
    {
        await using var app = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = _dbPath,
                    ["ChurchReader:AdminPin"] = "1234",
                    ["ChurchReader:SeedOnStartup"] = "true"
                })));

        using var admin = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Lead" })).StatusCode);

        // Set liturgical calendar to 29 Kiahk (Feast of the Nativity) so kat-04-29 is in season
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/live/calendar",
            new SetCalendarOverrideRequest("1741-04-29", UseVespersNextDay: false))).StatusCode);

        // Create playlist spanning Euchologion -> Skipped Incense -> Katameros -> Psalm 150
        var createResp = await admin.PostAsJsonAsync("/api/admin/playlists", new UpsertPlaylistRequest(
            Id: null,
            Name: "Feast Sunday Custom Order",
            Description: "Skip incense, include Nativity Gospel, jump to Psalm 150",
            Items:
            [
                new UpsertPlaylistItemInput("sec-thanksgiving", IsSkipped: false),
                new UpsertPlaylistItemInput("sec-incense-silent", IsSkipped: true),
                new UpsertPlaylistItemInput("kat-04-29", IsSkipped: false),
                new UpsertPlaylistItemInput("sec-psalm-150", IsSkipped: false)
            ]));
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);

        var created = await createResp.Content.ReadFromJsonAsync<PlaylistWithItems>();
        Assert.NotNull(created);
        Assert.Equal(4, created!.Items.Count);

        // Activate playlist -> jumps to first non-skipped chunk (euch-thanks-01)
        var activateResp = await admin.PostAsJsonAsync("/api/admin/live/playlist",
            new SetActivePlaylistRequest(created.Playlist.Id, JumpToStart: true));
        Assert.Equal(HttpStatusCode.OK, activateResp.StatusCode);

        var s1 = await activateResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal(created.Playlist.Id, s1!.ActivePlaylistId);
        Assert.Equal("Feast Sunday Custom Order", s1.ActivePlaylistName);
        Assert.Equal("euch-thanks-01", s1.Chunk!.Id);

        // Next -> euch-thanks-02
        var s2 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("euch-thanks-02", s2!.Chunk!.Id);

        // Next -> SKIPS sec-incense-silent and jumps straight across books to Katameros kat-04-29-01!
        var s3 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kat-04-29-01", s3!.Chunk!.Id);

        // Next -> jumps back to Euchologion Psalm 150!
        var s4 = await (await admin.PostAsync("/api/admin/live/next", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("euch-psalm150-01", s4!.Chunk!.Id);
        Assert.Null(s4.NextChunkId);

        // Prev -> back to kat-04-29-01
        var sBack = await (await admin.PostAsync("/api/admin/live/prev", null)).Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("kat-04-29-01", sBack!.Chunk!.Id);

        // Delete active playlist -> cleanly clears ActivePlaylistId
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/admin/playlists/{created.Playlist.Id}")).StatusCode);
        var liveAfterDelete = await admin.GetFromJsonAsync<LiveStatePayload>("/api/live");
        Assert.Null(liveAfterDelete!.ActivePlaylistId);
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
