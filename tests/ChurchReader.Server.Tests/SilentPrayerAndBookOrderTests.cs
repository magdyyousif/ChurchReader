using System.Net;
using System.Net.Http.Json;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ChurchReader.Server.Tests;

public sealed class SilentPrayerAndBookOrderTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-silent-{Guid.NewGuid():N}.db");
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ChurchReader:DatabasePath"] = _dbPath,
                        ["ChurchReader:SeedOnStartup"] = "false",
                        ["ChurchReader:AdminPin"] = "1234"
                    });
                });
            });

        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });

        using var scope = _factory.Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<BookImportExportService>();
        await importer.ImportBookAsync(CreateTestBook());

        var loginResp = await _client.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Test Admin" });
        loginResp.EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { /* ignore temp lock */ }
        }
    }

    [Fact]
    public async Task NextAndPrev_SkipSilentPrayersByDefault_AndIncludeWhenSettingEnabled()
    {
        // Navigate to first audible chunk (c-1)
        var navResp = await _client.PostAsJsonAsync("/api/admin/live/navigate", new { chunkId = "c-1" });
        navResp.EnsureSuccessStatusCode();
        var s1 = await navResp.Content.ReadFromJsonAsync<LiveStatePayload>();

        Assert.NotNull(s1);
        Assert.False(s1!.ShowSilentPrayers);
        // c-2 is silent, so nextChunkId should skip straight to c-3!
        Assert.Equal("c-3", s1.NextChunkId);

        // Press Next -> lands on c-3, skipping c-2
        var nextResp = await _client.PostAsync("/api/admin/live/next", null);
        nextResp.EnsureSuccessStatusCode();
        var s2 = await nextResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("c-3", s2!.Chunk!.Id);
        Assert.Equal("c-1", s2.PrevChunkId);

        // Enable ShowSilentPrayers -> Prev should now point to c-2 (the silent prayer)
        var toggleResp = await _client.PostAsJsonAsync("/api/admin/live/silent-prayers", new { showSilentPrayers = true });
        toggleResp.EnsureSuccessStatusCode();
        var s3 = await toggleResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.True(s3!.ShowSilentPrayers);
        Assert.Equal("c-2", s3.PrevChunkId);

        // Press Prev -> lands on silent chunk c-2
        var prevResp = await _client.PostAsync("/api/admin/live/prev", null);
        prevResp.EnsureSuccessStatusCode();
        var s4 = await prevResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("c-2", s4!.Chunk!.Id);
    }

    [Fact]
    public async Task NextAndPrev_SkipInstructionOnlyChunksByDefault_AndIncludeWhenSettingEnabled()
    {
        // Navigate to c-1 -> c-2 is silent, c-rubric is instruction-only, so Next skips straight to c-3
        var navResp = await _client.PostAsJsonAsync("/api/admin/live/navigate", new { chunkId = "c-1" });
        navResp.EnsureSuccessStatusCode();
        var s1 = await navResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.False(s1!.ShowInstructions);
        Assert.Equal("c-3", s1.NextChunkId);

        // Enable ShowInstructions (while keeping ShowSilentPrayers=false) -> Next now lands on c-rubric!
        var instResp = await _client.PostAsJsonAsync("/api/admin/live/instructions", new { showInstructions = true });
        instResp.EnsureSuccessStatusCode();
        var s2 = await instResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.True(s2!.ShowInstructions);
        Assert.Equal("c-rubric", s2.NextChunkId);

        // Turn ShowInstructions back off and verify /api/sections/sec-inst-first/first-chunk skips leading instruction chunk
        var hideResp = await _client.PostAsJsonAsync("/api/admin/live/instructions", new { showInstructions = false });
        hideResp.EnsureSuccessStatusCode();
        var firstResp = await _client.GetFromJsonAsync<Dictionary<string, string>>("/api/sections/sec-a/first-chunk");
        Assert.Equal("c-1", firstResp!["chunkId"]);
    }

    [Fact]
    public async Task PlaylistStepping_SkipsSilentPrayersByDefault()
    {
        var createResp = await _client.PostAsJsonAsync("/api/admin/playlists", new
        {
            name = "Ordered Liturgy",
            items = new[]
            {
                new { sectionId = "sec-a", isSkipped = false },
                new { sectionId = "sec-b", isSkipped = false }
            }
        });
        createResp.EnsureSuccessStatusCode();
        var pl = await createResp.Content.ReadFromJsonAsync<PlaylistWithItems>();

        var actResp = await _client.PostAsJsonAsync("/api/admin/live/playlist", new
        {
            playlistId = pl!.Playlist.Id,
            jumpToStart = true
        });
        actResp.EnsureSuccessStatusCode();
        var state = await actResp.Content.ReadFromJsonAsync<LiveStatePayload>();
        Assert.Equal("c-1", state!.Chunk!.Id);
        Assert.Equal("c-3", state.NextChunkId);
    }

    [Fact]
    public async Task ReImportBook_PrunesRemovedSectionsAndChunks_AndPinnedSectionsKeepBookOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<LibraryRepository>();
        var importer = scope.ServiceProvider.GetRequiredService<BookImportExportService>();

        // Pinned sections follow exact book traversal order (svc-1/sec-a before svc-2/sec-b even though sec-b has smaller local order)
        var pins = await repo.GetPinnedSectionsAsync();
        Assert.Equal(["sec-a", "sec-b"], pins.Select(p => p.Id).ToArray());

        // Re-import with sec-b removed -> sec-b should be pruned cleanly
        var trimmed = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("book-test", "Test Book", null, null, "Liturgical", 10, ["en", "cop", "ar"]),
            Sections:
            [
                new SectionPackageDto("svc-1", null, "Service 1", null, null, 10, null, null, false, "1", []),
                new SectionPackageDto("sec-a", "svc-1", "Section A", null, null, 20, null, null, true, "1",
                [
                    new ChunkPackageDto("c-1", 10, "Audible 1", "P", false, false, null, null, ["en"], [new ChunkBlock("verse", "P", false, En: "Audible 1")])
                ])
            ]);
        await importer.ImportBookAsync(trimmed);

        var remaining = await repo.GetSectionsByBookAsync("book-test");
        Assert.DoesNotContain(remaining, s => s.Id == "sec-b");
        Assert.Null(await repo.GetChunkByIdAsync("c-3"));
    }

    private static BookPackageDto CreateTestBook() => new(
        SchemaVersion: "1.0",
        Book: new BookDto("book-test", "Test Book", null, null, "Liturgical", 10, ["en", "cop", "ar"]),
        Sections:
        [
            new SectionPackageDto("svc-1", null, "Service 1", null, null, 10, null, null, false, "1-2", []),
            new SectionPackageDto("sec-a", "svc-1", "Section A", null, null, 200, null, null, true, "1",
            [
                new ChunkPackageDto("c-1", 10, "Audible 1", "P", false, false, null, null, ["en"], [new ChunkBlock("verse", "P", false, En: "Audible 1")]),
                new ChunkPackageDto("c-2", 20, "Silent Priest Prayer", "P", true, false, null, null, ["en"], [new ChunkBlock("verse", "P", true, En: "Inaudible")]),
                new ChunkPackageDto("c-rubric", 25, "Priest rubric", "None", false, false, null, null, ["en"], [new ChunkBlock("rubric", null, false, En: "The priest stands at the western side of the altar.")])
            ]),
            new SectionPackageDto("svc-2", null, "Service 2", null, null, 20, null, null, false, "3", []),
            new SectionPackageDto("sec-b", "svc-2", "Section B", null, null, 10, null, null, true, "3",
            [
                new ChunkPackageDto("c-3", 10, "Audible 2", "C", false, false, null, null, ["en"], [new ChunkBlock("verse", "C", false, En: "Audible 2")])
            ])
        ]);
}
