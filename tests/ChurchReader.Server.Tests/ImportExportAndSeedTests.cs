using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Search;
using ChurchReader.Server.Data.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ChurchReader.Server.Tests;

public sealed class ImportExportAndSeedTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    private string NewTempDbPath()
    {
        var p = Path.Combine(Path.GetTempPath(), $"churchreader-imp-{Guid.NewGuid():N}.db");
        _tempFiles.Add(p);
        return p;
    }

    [Fact]
    public async Task Seeder_PopulatesRichMultilingualLibraryAndIsIdempotent()
    {
        var dbPath = NewTempDbPath();
        var factory = new SqliteConnectionFactory(dbPath);
        new DatabaseMigrator(factory).Migrate();

        var library = new LibraryRepository(factory);
        var search = new SearchRepository(factory);
        var liveState = new LiveStateRepository(factory);
        var importExport = new BookImportExportService(factory, search);
        var seeder = new SampleLibrarySeeder(importExport, liveState);

        await seeder.SeedAsync();
        await seeder.SeedAsync(); // Idempotent re-run

        var books = await library.GetBooksAsync();
        Assert.Equal(["euchologion", "katameros"], books.Select(b => b.Id).ToArray());

        var orderedChunks = await library.GetOrderedChunksForBookAsync("euchologion");
        Assert.True(orderedChunks.Count >= 10);

        // Verify all 4 layout styles are present in the seed dataset
        Assert.Contains(orderedChunks, c => c.ColumnsJson.Contains("\"en\"") && c.ColumnsJson.Contains("\"cop\"") && c.ColumnsJson.Contains("\"ar\""));
        Assert.Contains(orderedChunks, c => c.Id == "euch-comm-hymn-01" && !c.ColumnsJson.Contains("\"cop\""));
        Assert.Contains(orderedChunks, c => c.Id == "euch-water-01" && !c.ColumnsJson.Contains("\"en\""));
        Assert.Contains(orderedChunks, c => c.Id == "euch-lent-short-01" && !c.ColumnsJson.Contains("\"ar\"") && !c.ColumnsJson.Contains("\"cop\""));

        // Verify inaudible prayer & cross-reference & active chunk initialization
        Assert.Contains(orderedChunks, c => c.Id == "euch-incense-01" && c.IsInaudible);
        Assert.Contains(orderedChunks, c => c.Id == "euch-basil-fathers-01" && c.CrossRefSectionId == "sec-psalm-150");

        var state = await liveState.GetAsync();
        Assert.Equal("euch-thanks-01", state.ActiveChunkId);

        // Verify FTS5 search immediately finds Arabic & Coptic seed text
        var hits = await search.SearchAsync("فلنشكر");
        Assert.Contains(hits, h => h.ChunkId == "euch-thanks-01");
    }

    [Fact]
    public async Task ExportAndImportBook_IntoBlankDb_ProducesByteEquivalentJsonAndOrder()
    {
        var sourceDb = NewTempDbPath();
        var srcFactory = new SqliteConnectionFactory(sourceDb);
        new DatabaseMigrator(srcFactory).Migrate();
        var srcSearch = new SearchRepository(srcFactory);
        var srcSvc = new BookImportExportService(srcFactory, srcSearch);
        var srcSeeder = new SampleLibrarySeeder(srcSvc, new LiveStateRepository(srcFactory));
        await srcSeeder.SeedAsync();

        var exported1 = await srcSvc.ExportBookAsync("euchologion");
        Assert.NotNull(exported1);
        var json1 = JsonSerializer.Serialize(exported1, BookImportExportService.CanonicalJsonOptions);

        // Import into a completely blank DB
        var targetDb = NewTempDbPath();
        var tgtFactory = new SqliteConnectionFactory(targetDb);
        new DatabaseMigrator(tgtFactory).Migrate();
        var tgtSearch = new SearchRepository(tgtFactory);
        var tgtSvc = new BookImportExportService(tgtFactory, tgtSearch);

        var parsed = JsonSerializer.Deserialize<BookPackageDto>(json1, BookImportExportService.CanonicalJsonOptions)!;
        await tgtSvc.ImportBookAsync(parsed);

        var exported2 = await tgtSvc.ExportBookAsync("euchologion");
        Assert.NotNull(exported2);
        var json2 = JsonSerializer.Serialize(exported2, BookImportExportService.CanonicalJsonOptions);

        Assert.Equal(json1, json2);

        // Ordering & FTS5 search match identically
        var srcChunks = await new LibraryRepository(srcFactory).GetOrderedChunksForBookAsync("euchologion");
        var tgtChunks = await new LibraryRepository(tgtFactory).GetOrderedChunksForBookAsync("euchologion");
        Assert.Equal(srcChunks.Select(c => c.Id), tgtChunks.Select(c => c.Id));

        var tgtHits = await tgtSearch.SearchAsync("هلليلويا");
        Assert.Contains(tgtHits, h => h.ChunkId == "euch-psalm150-01");
    }

    [Fact]
    public async Task AdminImportExportEndpoints_RoundTripFullLibraryOverHttp()
    {
        var dbA = NewTempDbPath();
        var dbB = NewTempDbPath();

        await using var appA = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = dbA,
                    ["ChurchReader:SeedOnStartup"] = "true"
                })));

        using var clientA = appA.CreateClient();
        var loginA = await clientA.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Admin A" });
        Assert.Equal(HttpStatusCode.OK, loginA.StatusCode);

        var exportResp = await clientA.GetAsync("/api/admin/export-library");
        Assert.Equal(HttpStatusCode.OK, exportResp.StatusCode);
        var backup = await exportResp.Content.ReadFromJsonAsync<LibraryBackupDto>(BookImportExportService.CanonicalJsonOptions);
        Assert.NotNull(backup);
        Assert.Equal(2, backup!.Books.Count);
        Assert.Equal(2, backup.LiturgicalVariables.Count);
        Assert.Equal(3, backup.ChurchProfile.Count);

        await using var appB = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ChurchReader:DatabasePath"] = dbB,
                    ["ChurchReader:SeedOnStartup"] = "false"
                })));

        using var clientB = appB.CreateClient();
        var loginB = await clientB.PostAsJsonAsync("/api/auth/login", new { pin = "1234", deviceName = "Admin B" });
        Assert.Equal(HttpStatusCode.OK, loginB.StatusCode);

        var importResp = await clientB.PostAsJsonAsync("/api/admin/import-library", backup, BookImportExportService.CanonicalJsonOptions);
        Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);

        var reExportResp = await clientB.GetAsync("/api/admin/export-library");
        Assert.Equal(HttpStatusCode.OK, reExportResp.StatusCode);
        var backupB = await reExportResp.Content.ReadFromJsonAsync<LibraryBackupDto>(BookImportExportService.CanonicalJsonOptions);

        Assert.Equal(
            JsonSerializer.Serialize(backup, BookImportExportService.CanonicalJsonOptions),
            JsonSerializer.Serialize(backupB, BookImportExportService.CanonicalJsonOptions));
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
