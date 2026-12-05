using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using ChurchReader.Server.Auth;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class SignalRHubTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    private WebApplicationFactory<Program> CreateApp(string dbPath, bool seed = true)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = dbPath,
                    ["ChurchReader:AdminPin"] = "1234",
                    ["ChurchReader:SeedOnStartup"] = seed ? "true" : "false"
                })));
    }

    private string NewTempDb()
    {
        var p = Path.Combine(Path.GetTempPath(), $"churchreader-hub-{Guid.NewGuid():N}.db");
        _tempFiles.Add(p);
        return p;
    }

    private static HubConnection BuildHubConnection(WebApplicationFactory<Program> app, string query = "")
    {
        var baseUri = app.Server.BaseAddress;
        var hubUri = new Uri(baseUri, "/hubs/reader" + query);
        return new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();
    }

    private static async Task<T> ReadUntilAsync<T>(ChannelReader<T> reader, Func<T, bool> predicate, int timeoutMs = 5000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        while (await reader.WaitToReadAsync(cts.Token))
        {
            while (reader.TryRead(out var item))
            {
                if (predicate(item))
                {
                    return item;
                }
            }
        }
        throw new TimeoutException("Timed out waiting for expected SignalR event.");
    }

    [Fact]
    public async Task ReaderHub_HydratesAndBroadcastsLiveNavigationAndDateOverridesToAllTablets()
    {
        var dbPath = NewTempDb();
        await using var app = CreateApp(dbPath, seed: true);
        using var adminHttp = app.CreateClient();

        // Login as Admin
        var loginResp = await adminHttp.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Lead iPad" });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        // Connect 3 reader tablets + 1 admin hub listener
        var tabletChannels = new List<Channel<LiveStatePayload>>();
        var tabletConns = new List<HubConnection>();

        for (var i = 0; i < 3; i++)
        {
            var ch = Channel.CreateUnbounded<LiveStatePayload>();
            var conn = BuildHubConnection(app);
            conn.On<LiveStatePayload>(LiveBroadcastService.LiveStateUpdatedEvent, payload => ch.Writer.TryWrite(payload));
            await conn.StartAsync();

            var initial = await ReadUntilAsync(ch.Reader, p => p.Chunk?.Id == "euch-thanks-01");
            Assert.Equal("Reading", initial.Mode);
            Assert.Equal("warm-dark", initial.Theme);

            tabletChannels.Add(ch);
            tabletConns.Add(conn);
        }

        // Verify ConnectedReaderCount == 3
        var liveSnapshot = await adminHttp.GetFromJsonAsync<LiveStatePayload>("/api/live");
        Assert.Equal(3, liveSnapshot!.ConnectedReaderCount);

        // Step Next -> euch-thanks-02 (contains {{ChristAction}})
        var nextResp = await adminHttp.PostAsync("/api/admin/live/next", null);
        Assert.Equal(HttpStatusCode.OK, nextResp.StatusCode);

        foreach (var ch in tabletChannels)
        {
            var pushed = await ReadUntilAsync(ch.Reader, p => p.Chunk?.Id == "euch-thanks-02");
            Assert.NotNull(pushed.Chunk);
        }

        // Override Coptic date to 29 Kiahk (Nativity) -> all 3 tablets immediately receive "was born" / "ولدت"
        var calResp = await adminHttp.PostAsJsonAsync("/api/admin/live/calendar", new SetCalendarOverrideRequest("1741-04-29", false));
        Assert.Equal(HttpStatusCode.OK, calResp.StatusCode);

        foreach (var ch in tabletChannels)
        {
            var nativityPush = await ReadUntilAsync(ch.Reader, p =>
                p.Chunk?.Id == "euch-thanks-02" &&
                p.Chunk.Blocks.Any(b => b.En?.Contains("was born") == true));
            Assert.Equal("29 Kiahk 1741", nativityPush.LiturgicalDay.CopticDate.FormattedEn);
            Assert.Contains("ولدت", nativityPush.Chunk!.Blocks[1].Ar!);
            Assert.Contains("ⲁⲩⲙⲁⲥⲕ", nativityPush.Chunk.Blocks[1].Cop!);
        }

        // Step Next twice from euch-thanks-02 -> euch-incense-01 -> euch-gospel-nativity-01 (skips Annual & Lent slots!)
        await adminHttp.PostAsync("/api/admin/live/next", null); // euch-incense-01
        await adminHttp.PostAsync("/api/admin/live/next", null); // euch-gospel-nativity-01

        foreach (var ch in tabletChannels)
        {
            var gospelPush = await ReadUntilAsync(ch.Reader, p => p.Chunk?.Id == "euch-gospel-nativity-01");
            Assert.Equal("Nativity Gospel Response", gospelPush.Chunk!.Label);
        }

        foreach (var conn in tabletConns)
        {
            await conn.DisposeAsync();
        }
    }

    [Fact]
    public async Task LiveState_PersistsAcrossServerRestartAndHydratesNewTablets()
    {
        var dbPath = NewTempDb();

        // Boot 1: Navigate, switch theme to warm-light, Standby mode, and Coptic date override
        await using (var app1 = CreateApp(dbPath, seed: true))
        {
            using var admin1 = app1.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await admin1.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Phone 1" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin1.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("euch-psalm150-01"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin1.PostAsJsonAsync("/api/admin/live/theme", new SetThemeRequest("warm-light"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin1.PostAsJsonAsync("/api/admin/live/mode", new SetModeRequest("Standby"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin1.PostAsJsonAsync("/api/admin/live/calendar", new SetCalendarOverrideRequest("1741-05-11", false))).StatusCode);
        }

        // Boot 2: Fresh server on same SQLite DB (no re-seed)
        await using (var app2 = CreateApp(dbPath, seed: false))
        {
            var ch = Channel.CreateUnbounded<LiveStatePayload>();
            await using var tablet = BuildHubConnection(app2);
            tablet.On<LiveStatePayload>(LiveBroadcastService.LiveStateUpdatedEvent, p => ch.Writer.TryWrite(p));
            await tablet.StartAsync();

            var hydrated = await ReadUntilAsync(ch.Reader, p => p.Chunk?.Id == "euch-psalm150-01");
            Assert.Equal("Standby", hydrated.Mode);
            Assert.Equal("warm-light", hydrated.Theme);
            Assert.Equal("1741-05-11", hydrated.CopticDateOverride);
            Assert.Equal("11 Touba 1741", hydrated.LiturgicalDay.CopticDate.FormattedEn);
        }
    }

    [Fact]
    public async Task ControlTransfer_BroadcastsEventToAdminHubClients()
    {
        var dbPath = NewTempDb();
        await using var app = CreateApp(dbPath, seed: true);
        using var adminA = app.CreateClient();
        using var adminB = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await adminA.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Admin A" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminB.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Admin B" })).StatusCode);

        var transferChannel = Channel.CreateUnbounded<ControlTransferEvent>();
        await using var adminHubConn = BuildHubConnection(app, "?role=admin");
        adminHubConn.On<ControlTransferEvent>(LiveBroadcastService.ControlTransferredEvent, ev => transferChannel.Writer.TryWrite(ev));
        await adminHubConn.StartAsync();

        Assert.Equal(HttpStatusCode.OK, (await adminB.PostAsync("/api/admin/take-over", null)).StatusCode);

        var ev = await ReadUntilAsync(transferChannel.Reader, e => e.NewControllerName == "Admin B");
        Assert.Equal("Admin A", ev.PreviousControllerName);
        Assert.Equal("Admin B", ev.NewControllerName);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var db in _tempFiles)
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var p = db + suffix;
                if (File.Exists(p))
                {
                    try { File.Delete(p); } catch { }
                }
            }
        }
    }
}
