using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class ContentEditorTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-edit-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task LiveTypoFix_UpdatesSearchAndPushesImmediatelyToConnectedTablets()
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
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Editor" })).StatusCode);

        // Connect a tablet listening to LiveStateUpdated (active chunk is euch-thanks-01)
        var ch = Channel.CreateUnbounded<LiveStatePayload>();
        await using var tablet = new HubConnectionBuilder()
            .WithUrl(new Uri(app.Server.BaseAddress, "/hubs/reader"), opts =>
            {
                opts.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                opts.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        tablet.On<LiveStatePayload>(LiveBroadcastService.LiveStateUpdatedEvent, p => ch.Writer.TryWrite(p));
        await tablet.StartAsync();

        // Fetch raw editable chunk
        var current = await admin.GetFromJsonAsync<EditableChunkDto>("/api/admin/chunks/euch-thanks-01");
        Assert.NotNull(current);
        Assert.Equal(2, current!.Blocks.Count);

        // Fix a typo & push live
        var editedBlocks = current.Blocks.ToList();
        editedBlocks[1] = editedBlocks[1] with { En = "Let us give heartfelt thanks to the merciful God (corrected)." };

        var putResp = await admin.PutAsJsonAsync("/api/admin/chunks/euch-thanks-01", new UpdateChunkRequest(
            Label: current.Label,
            SpeakerRole: current.SpeakerRole,
            IsInaudible: current.IsInaudible,
            IsSeasonal: current.IsSeasonal,
            LiturgicalRuleJson: current.LiturgicalRuleJson,
            CrossRefSectionId: current.CrossRefSectionId,
            Columns: current.Columns,
            Blocks: editedBlocks,
            PushLiveIfActive: true));
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        // Verify tablet immediately receives corrected text
        using var cts = new CancellationTokenSource(5000);
        LiveStatePayload? pushed = null;
        while (await ch.Reader.WaitToReadAsync(cts.Token))
        {
            while (ch.Reader.TryRead(out var item))
            {
                if (item.Chunk?.Blocks.Any(b => b.En?.Contains("heartfelt thanks") == true) == true)
                {
                    pushed = item;
                    break;
                }
            }
            if (pushed is not null) break;
        }
        Assert.NotNull(pushed);

        // Verify FTS5 search immediately indexes the updated wording
        var searchResp = await admin.GetAsync("/api/search?q=heartfelt");
        var searchBody = await searchResp.Content.ReadAsStringAsync();
        Assert.Contains("euch-thanks-01", searchBody);
    }

    [Fact]
    public async Task SplitAndMergeChunk_PreservesAllBlocksAndCanonicalOrder()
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
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Editor" })).StatusCode);

        // euch-thanks-01 has 2 blocks -> split at index 1
        var splitResp = await admin.PostAsJsonAsync("/api/admin/chunks/euch-thanks-01/split",
            new SplitChunkRequest(SplitAtBlockIndex: 1, NewChunkLabel: "Opening Verse Split"));
        Assert.Equal(HttpStatusCode.OK, splitResp.StatusCode);

        var split = await splitResp.Content.ReadFromJsonAsync<SplitChunkResult>();
        Assert.NotNull(split);
        Assert.Single(split!.FirstChunk.Blocks);
        Assert.Single(split.SecondChunk.Blocks);
        Assert.Equal("Opening Verse Split", split.SecondChunk.Label);
        Assert.True(split.FirstChunk.CanonicalOrder < split.SecondChunk.CanonicalOrder);

        // Merge back with next chunk -> restores 2 blocks cleanly
        var mergeResp = await admin.PostAsync("/api/admin/chunks/euch-thanks-01/merge-next", null);
        Assert.Equal(HttpStatusCode.OK, mergeResp.StatusCode);

        var merged = await mergeResp.Content.ReadFromJsonAsync<EditableChunkDto>();
        Assert.NotNull(merged);
        Assert.Equal(2, merged!.Blocks.Count);

        // Second chunk no longer exists
        var deletedCheck = await admin.GetAsync($"/api/admin/chunks/{split.SecondChunk.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deletedCheck.StatusCode);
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
