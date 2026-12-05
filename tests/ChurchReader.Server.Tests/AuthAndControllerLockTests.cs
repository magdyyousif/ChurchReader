using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using ChurchReader.Server.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class AuthAndControllerLockTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    private WebApplicationFactory<Program> CreateApp(string adminPin = "4821")
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-auth-{Guid.NewGuid():N}.db");
        _tempFiles.Add(dbPath);
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = dbPath,
                    ["ChurchReader:AdminPin"] = adminPin
                })));
    }

    [Fact]
    public async Task Login_RejectsInvalidPinAndProtectsAdminEndpoints()
    {
        await using var app = CreateApp("4821");
        using var client = app.CreateClient();

        // Unauthenticated admin request returns 401
        var unauth = await client.GetAsync("/api/admin/export-library");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Wrong PIN returns 401
        var bad = await client.PostAsJsonAsync("/api/auth/login", new { pin = "0000", deviceName = "Bad Device" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        // Valid PIN sets HttpOnly cookie and succeeds
        var ok = await client.PostAsJsonAsync("/api/auth/login", new { pin = "4821", deviceName = "Deacon Mark's iPad" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains(ok.Headers.GetValues("Set-Cookie"), c =>
            c.Contains("ChurchReader.Admin=") && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));

        var status = await ok.Content.ReadFromJsonAsync<AuthStatusResponse>();
        Assert.NotNull(status);
        Assert.True(status!.Authenticated);
        Assert.True(status.IsActiveController);
        Assert.Equal("Deacon Mark's iPad", status.ActiveControllerName);
    }

    [Fact]
    public async Task Login_SupportsSha256HashedPinInConfig()
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("9876"))).ToLowerInvariant();
        await using var app = CreateApp($"sha256:{hash}");
        using var client = app.CreateClient();

        var bad = await client.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Phone" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        var ok = await client.PostAsJsonAsync("/api/auth/login", new { pin = "9876", deviceName = "Phone" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task MultiAdmin_ObserveModeRejectsMutationUntilTakeOverControl()
    {
        await using var app = CreateApp("4821");
        using var adminA = app.CreateClient();
        using var adminB = app.CreateClient();

        // Admin A logs in -> automatically becomes Active Controller
        var loginA = await adminA.PostAsJsonAsync("/api/auth/login", new { pin = "4821", deviceName = "Deacon Mark's iPad" });
        var statusA = await loginA.Content.ReadFromJsonAsync<AuthStatusResponse>();
        Assert.True(statusA!.IsActiveController);

        // Admin A can invoke live control endpoint
        Assert.Equal(HttpStatusCode.OK, (await adminA.PostAsync("/api/admin/live/verify-control", null)).StatusCode);

        // Admin B logs in -> starts in Observe Mode
        var loginB = await adminB.PostAsJsonAsync("/api/auth/login", new { pin = "4821", deviceName = "Fr. John's Phone" });
        var statusB = await loginB.Content.ReadFromJsonAsync<AuthStatusResponse>();
        Assert.True(statusB!.Authenticated);
        Assert.False(statusB.IsActiveController);
        Assert.Equal("Deacon Mark's iPad", statusB.ActiveControllerName);

        // Admin B is blocked (409 Conflict) while in Observe Mode
        var conflictB = await adminB.PostAsync("/api/admin/live/verify-control", null);
        Assert.Equal(HttpStatusCode.Conflict, conflictB.StatusCode);

        // Admin B presses Take Over Control -> succeeds & displaces Admin A
        var takeOverResp = await adminB.PostAsync("/api/admin/take-over", null);
        Assert.Equal(HttpStatusCode.OK, takeOverResp.StatusCode);
        var afterTakeOverB = await takeOverResp.Content.ReadFromJsonAsync<AuthStatusResponse>();
        Assert.True(afterTakeOverB!.IsActiveController);
        Assert.Equal("Fr. John's Phone", afterTakeOverB.ActiveControllerName);

        // Admin B now passes live-control check, while Admin A is displaced to Observe Mode (409)
        Assert.Equal(HttpStatusCode.OK, (await adminB.PostAsync("/api/admin/live/verify-control", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminA.PostAsync("/api/admin/live/verify-control", null)).StatusCode);

        var meA = await adminA.GetFromJsonAsync<AuthStatusResponse>("/api/auth/me");
        Assert.False(meA!.IsActiveController);
        Assert.Equal("Fr. John's Phone", meA.ActiveControllerName);

        // Admin B logs out -> lock is released cleanly
        Assert.Equal(HttpStatusCode.OK, (await adminB.PostAsync("/api/auth/logout", null)).StatusCode);
        var meAfterLogout = await adminA.GetFromJsonAsync<AuthStatusResponse>("/api/auth/me");
        Assert.Null(meAfterLogout!.ActiveControllerId);
    }

    [Fact]
    public async Task Login_RateLimitsAfterRepeatedFailedAttempts()
    {
        await using var app = CreateApp("4821");
        using var client = app.CreateClient();

        for (var i = 0; i < 10; i++)
        {
            var resp = await client.PostAsJsonAsync("/api/auth/login", new { pin = "0000", deviceName = "Brute" });
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        var limited = await client.PostAsJsonAsync("/api/auth/login", new { pin = "4821", deviceName = "Brute" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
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
