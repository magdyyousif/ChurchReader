using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class SectionCommentaryTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"churchreader-comm-{Guid.NewGuid():N}.db");
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task SectionCommentary_CanBeSavedClearedInheritedFromParentAndRoundTrippedInExport()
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

        var book = new BookPackageDto(
            SchemaVersion: "1.0",
            Book: new BookDto("euchologion", "The Holy Euchologion", null, null, "Liturgical", 10, ["en", "ar"]),
            Sections:
            [
                new SectionPackageDto("sec-parent", null, "Offering of the Lamb", null, null, 10, null, null, false, null, []),
                new SectionPackageDto("sec-thanks", "sec-parent", "Prayer of Thanksgiving", "صلاة الشكر", null, 10, null, null, false, null,
                [
                    new ChunkPackageDto("th-1", 10, "Opening", "P", false, false, null, null, ["en", "ar"],
                    [
                        new ChunkBlock("verse", "P", false, "Let us give thanks.", null, "فلنشكر.")
                    ])
                ]),
                new SectionPackageDto("sec-child-no-comm", "sec-parent", "Absolution of the Servants", null, null, 20, null, null, false, null,
                [
                    new ChunkPackageDto("ab-1", 10, "Absolution", "P", false, false, null, null, ["en"],
                    [
                        new ChunkBlock("verse", "P", false, "May Your servants be absolved.")
                    ])
                ])
            ]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", book)).StatusCode);

        // Navigate to th-1 -> initially no commentary
        var initial = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("th-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Null(initial!.ActiveSectionCommentary);

        // Add commentary on leaf section sec-thanks
        var saveResp = await admin.PutAsJsonAsync("/api/admin/sections/sec-thanks/commentary",
            new SetSectionCommentaryRequest(
                "The Prayer of Thanksgiving teaches us to thank God in every condition.",
                "صلاة الشكر تعلمنا أن نشكر الله على كل حال."));
        Assert.Equal(HttpStatusCode.OK, saveResp.StatusCode);

        // Live snapshot immediately exposes ActiveSectionCommentary for tablets
        var live = await admin.GetFromJsonAsync<LiveStatePayload>("/api/live", JsonOpts);
        Assert.NotNull(live?.ActiveSectionCommentary);
        Assert.Equal("sec-thanks", live!.ActiveSectionCommentary!.SectionId);
        Assert.Equal("Prayer of Thanksgiving", live.ActiveSectionCommentary.SectionTitleEn);
        Assert.Contains("thank God in every condition", live.ActiveSectionCommentary.TextEn);
        Assert.Contains("نشكر الله", live.ActiveSectionCommentary.TextAr);

        // TOC marks HasCommentary = true on sec-thanks
        var toc = await admin.GetFromJsonAsync<EvaluatedBookToc>("/api/books/euchologion/toc", JsonOpts);
        var parentNode = toc!.Sections.Single(s => s.Id == "sec-parent");
        Assert.True(parentNode.Children.Single(c => c.Id == "sec-thanks").HasCommentary);
        Assert.False(parentNode.Children.Single(c => c.Id == "sec-child-no-comm").HasCommentary);

        // Parent section commentary applies to child sections that lack their own commentary
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/sections/sec-parent/commentary",
            new SetSectionCommentaryRequest("General note on the Offering of the Lamb.", null))).StatusCode);

        var onChild = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("ab-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Equal("sec-parent", onChild!.ActiveSectionCommentary?.SectionId);
        Assert.Equal("General note on the Offering of the Lamb.", onChild.ActiveSectionCommentary?.TextEn);

        // Export book preserves commentary, and re-importing without commentary preserves existing DB commentary!
        var exported = await admin.GetFromJsonAsync<BookPackageDto>("/api/admin/export-book/euchologion", JsonOpts);
        Assert.Contains("thank God in every condition", exported!.Sections.Single(s => s.Id == "sec-thanks").CommentaryEn);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admin/import-book", book)).StatusCode);
        var afterReimport = await admin.GetFromJsonAsync<JsonElement>("/api/sections/sec-thanks/commentary", JsonOpts);
        Assert.Contains("thank God in every condition", afterReimport.GetProperty("commentaryEn").GetString());

        // Clearing commentary removes it cleanly
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/sections/sec-thanks/commentary",
            new SetSectionCommentaryRequest(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/admin/sections/sec-parent/commentary",
            new SetSectionCommentaryRequest(null, null))).StatusCode);
        var cleared = await (await admin.PostAsJsonAsync("/api/admin/live/navigate", new NavigateRequest("th-1")))
            .Content.ReadFromJsonAsync<LiveStatePayload>(JsonOpts);
        Assert.Null(cleared!.ActiveSectionCommentary);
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
