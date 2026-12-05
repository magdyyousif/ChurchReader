using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ChurchReader.Server.Tests;

public class HealthEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task HealthEndpoint_ReturnsHealthyJson()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("healthy", payload.GetProperty("status").GetString());
        Assert.Equal("ChurchReader.Server", payload.GetProperty("service").GetString());
    }

    [Fact]
    public async Task RootRoute_ServesCompiledWebShell()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<title>ChurchReader</title>", html);
        Assert.Contains("<div id=\"root\"></div>", html);
        Assert.DoesNotContain("fonts.googleapis.com", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fonts.gstatic.com", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PwaManifestServiceWorkerAndOfflineFonts_AreBundledWithZeroExternalFontUrls()
    {
        using var client = factory.CreateClient();

        var manifestResp = await client.GetAsync("/manifest.json");
        Assert.Equal(HttpStatusCode.OK, manifestResp.StatusCode);
        var manifest = await manifestResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ChurchReader", manifest.GetProperty("name").GetString());
        Assert.Equal("fullscreen", manifest.GetProperty("display").GetString());

        var swResp = await client.GetAsync("/sw.js");
        Assert.Equal(HttpStatusCode.OK, swResp.StatusCode);

        var iconResp = await client.GetAsync("/icons/church-cross.svg");
        Assert.Equal(HttpStatusCode.OK, iconResp.StatusCode);

        // Locate built wwwroot/assets from ChurchReader.Server project directory
        var assetsDir = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "ChurchReader.Server", "wwwroot", "assets"));
        Assert.True(Directory.Exists(assetsDir), $"Expected built assets at {assetsDir}");

        var woff2Files = Directory.GetFiles(assetsDir, "*.woff2")
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Contains(woff2Files, f => f!.Contains("literata", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(woff2Files, f => f!.Contains("inter", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(woff2Files, f => f!.Contains("amiri", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(woff2Files, f => f!.Contains("noto-sans-coptic", StringComparison.OrdinalIgnoreCase));

        foreach (var cssFile in Directory.GetFiles(assetsDir, "*.css"))
        {
            var css = await File.ReadAllTextAsync(cssFile);
            Assert.DoesNotContain("fonts.googleapis.com", css, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("fonts.gstatic.com", css, StringComparison.OrdinalIgnoreCase);
        }
    }
}
