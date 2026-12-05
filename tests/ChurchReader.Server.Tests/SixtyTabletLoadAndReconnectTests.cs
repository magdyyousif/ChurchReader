using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Xunit.Abstractions;

namespace ChurchReader.Server.Tests;

/// <summary>
/// CR-30: 60-Tablet SignalR Load &amp; Wi-Fi Reconnect Storm Test Harness.
/// Proves 60 concurrent congregation tablet clients receive every live stanza push
/// with zero dropped revisions, low fan-out latency, and full recovery after a simultaneous Wi-Fi drop.
/// </summary>
public sealed class SixtyTabletLoadAndReconnectTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int TabletCount = 60;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-load60-{Guid.NewGuid():N}.db");
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _adminClient = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = _dbPath,
                    ["ChurchReader:AdminPin"] = "1234",
                    ["ChurchReader:SeedOnStartup"] = "true"
                })));

        _adminClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var login = await _adminClient.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "LoadTest Admin" });
        login.EnsureSuccessStatusCode();
    }

    public async Task DisposeAsync()
    {
        _adminClient.Dispose();
        await _factory.DisposeAsync();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { /* ignore temp lock */ }
        }
    }

    private HubConnection CreateTabletConnection()
    {
        var hubUri = new Uri(_factory.Server.BaseAddress, "/hubs/reader?role=reader");
        return new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();
    }

    [Fact]
    public async Task SixtyConcurrentTablets_ReceiveAllPushesWithoutDroppedRevisions_AndSurviveReconnectStorm()
    {
        var tablets = new List<HubConnection>(TabletCount);
        var latestRevisions = new ConcurrentDictionary<int, int>();
        var pushTimestamps = new ConcurrentDictionary<(int Tablet, int Revision), long>();
        var hydratedTcs = Enumerable.Range(0, TabletCount)
            .Select(_ => new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();

        // 1. Connect 60 simultaneous congregation tablets
        for (var i = 0; i < TabletCount; i++)
        {
            var idx = i;
            var conn = CreateTabletConnection();
            conn.On<LiveStatePayload>(LiveBroadcastService.LiveStateUpdatedEvent, payload =>
            {
                latestRevisions[idx] = payload.Revision;
                pushTimestamps[(idx, payload.Revision)] = Stopwatch.GetTimestamp();
                hydratedTcs[idx].TrySetResult(payload.Revision);
            });
            tablets.Add(conn);
        }

        try
        {
            await Task.WhenAll(tablets.Select(t => t.StartAsync()));
            await Task.WhenAll(hydratedTcs.Select(t => t.Task)).WaitAsync(TimeSpan.FromSeconds(15));

            // Confirm server tracks all 60 connected tablets
            var liveBefore = await _adminClient.GetFromJsonAsync<LiveStatePayload>("/api/live");
            Assert.NotNull(liveBefore);
            Assert.Equal(TabletCount, liveBefore!.ConnectedReaderCount);

            // 2. Push 6 consecutive stanza advances and measure fan-out latency across all 60 tablets
            var latenciesMs = new List<double>(TabletCount * 6);
            string[] targetChunks =
            [
                "euch-thanks-01",
                "euch-thanks-02",
                "euch-psalm150-01",
                "euch-comm-hymn-01",
                "euch-thanks-01",
                "euch-thanks-02"
            ];

            int lastRevision = liveBefore.Revision;
            foreach (var chunkId in targetChunks)
            {
                var t0 = Stopwatch.GetTimestamp();
                var resp = await _adminClient.PostAsJsonAsync("/api/admin/live/navigate", new { chunkId });
                resp.EnsureSuccessStatusCode();
                var pushed = await resp.Content.ReadFromJsonAsync<LiveStatePayload>();
                Assert.NotNull(pushed);
                lastRevision = pushed!.Revision;

                // Wait until all 60 tablets observe this exact revision
                var deadline = Stopwatch.StartNew();
                while (deadline.Elapsed < TimeSpan.FromSeconds(5))
                {
                    if (Enumerable.Range(0, TabletCount).All(idx => latestRevisions.GetValueOrDefault(idx) >= lastRevision))
                    {
                        break;
                    }
                    await Task.Delay(10);
                }

                for (var idx = 0; idx < TabletCount; idx++)
                {
                    Assert.True(
                        latestRevisions.GetValueOrDefault(idx) >= lastRevision,
                        $"Tablet {idx} missed revision {lastRevision}");
                    if (pushTimestamps.TryGetValue((idx, lastRevision), out var tRecv))
                    {
                        latenciesMs.Add(Math.Max(0, Stopwatch.GetElapsedTime(t0, tRecv).TotalMilliseconds));
                    }
                }
            }

            latenciesMs.Sort();
            var p50 = latenciesMs[(int)(latenciesMs.Count * 0.50)];
            var p95 = latenciesMs[(int)(latenciesMs.Count * 0.95)];
            var p99 = latenciesMs[(int)(latenciesMs.Count * 0.99)];
            output.WriteLine($"60-Tablet Broadcast Fan-Out ({latenciesMs.Count} deliveries): p50={p50:F1}ms, p95={p95:F1}ms, p99={p99:F1}ms");

            // 3. Simulate simultaneous Wi-Fi drop across all 60 tablets while admin advances live state
            await Task.WhenAll(tablets.Select(t => t.StopAsync()));

            var standbyResp = await _adminClient.PostAsJsonAsync("/api/admin/live/mode", new { mode = "Standby" });
            standbyResp.EnsureSuccessStatusCode();
            var resumeResp = await _adminClient.PostAsJsonAsync("/api/admin/live/navigate", new { chunkId = "euch-psalm150-01" });
            resumeResp.EnsureSuccessStatusCode();
            var targetPostDrop = await resumeResp.Content.ReadFromJsonAsync<LiveStatePayload>();
            var targetRev = targetPostDrop!.Revision;

            // 4. Simultaneous reconnect storm: all 60 tablets reconnect concurrently
            var stormSw = Stopwatch.StartNew();
            await Task.WhenAll(tablets.Select(t => t.StartAsync()));

            var recoverDeadline = Stopwatch.StartNew();
            while (recoverDeadline.Elapsed < TimeSpan.FromSeconds(10))
            {
                if (Enumerable.Range(0, TabletCount).All(idx => latestRevisions.GetValueOrDefault(idx) >= targetRev))
                {
                    break;
                }
                await Task.Delay(15);
            }
            stormSw.Stop();
            output.WriteLine($"60-Tablet Reconnect Storm Full Convergence: {stormSw.ElapsedMilliseconds}ms");

            for (var idx = 0; idx < TabletCount; idx++)
            {
                Assert.True(
                    latestRevisions.GetValueOrDefault(idx) >= targetRev,
                    $"Tablet {idx} did not converge to revision {targetRev} after reconnect storm.");
            }
            Assert.True(stormSw.Elapsed < TimeSpan.FromSeconds(10), "Reconnect storm convergence exceeded 10s budget.");
        }
        finally
        {
            await Task.WhenAll(tablets.Select(t => t.DisposeAsync().AsTask()));
        }
    }
}
