using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Search;
using ChurchReader.Server.Data.Seed;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ChurchReaderOptions>(
    builder.Configuration.GetSection(ChurchReaderOptions.SectionName));
builder.Services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
builder.Services.AddSingleton<DatabaseMigrator>();
builder.Services.AddSingleton<LibraryRepository>();
builder.Services.AddSingleton<LiveStateRepository>();
builder.Services.AddSingleton<LiturgicalVariableRepository>();
builder.Services.AddSingleton<SearchRepository>();
builder.Services.AddSingleton<BookImportExportService>();
builder.Services.AddSingleton<SampleLibrarySeeder>();
builder.Services.AddSingleton<CopticCalendarService>();
builder.Services.AddSingleton<LiturgicalRuleEvaluator>();
builder.Services.AddSingleton<LiturgicalVariableResolver>();
builder.Services.AddSingleton<TocService>();
builder.Services.AddSignalR();

var app = builder.Build();

app.Services.GetRequiredService<DatabaseMigrator>().Migrate();

var opts = app.Services.GetRequiredService<IOptions<ChurchReaderOptions>>().Value;
if (args.Contains("--seed", StringComparer.OrdinalIgnoreCase) || opts.SeedOnStartup)
{
    await app.Services.GetRequiredService<SampleLibrarySeeder>().SeedAsync();
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "healthy",
    service = "ChurchReader.Server",
    utcNow = DateTime.UtcNow
}));

app.MapGet("/api/books", async (LibraryRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetBooksAsync(ct)));

app.MapGet("/api/books/{bookId}/tree", async (string bookId, LibraryRepository repo, CancellationToken ct) =>
{
    var book = await repo.GetBookByIdAsync(bookId, ct);
    if (book is null)
    {
        return Results.NotFound();
    }

    var tree = await repo.GetSectionTreeAsync(bookId, ct);
    return Results.Ok(new { book, sections = tree });
});

app.MapGet("/api/search", async (string? q, string? bookId, int? limit, SearchRepository search, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(q))
    {
        return Results.Ok(Array.Empty<SearchHit>());
    }

    var hits = await search.SearchAsync(q, bookId, limit ?? 25, ct);
    return Results.Ok(hits);
});

app.MapPost("/api/admin/import-book", async (BookPackageDto package, BookImportExportService svc, CancellationToken ct) =>
{
    await svc.ImportBookAsync(package, ct);
    return Results.Ok(new { imported = true, bookId = package.Book.Id });
});

app.MapGet("/api/admin/export-book/{bookId}", async (string bookId, BookImportExportService svc, CancellationToken ct) =>
{
    var exported = await svc.ExportBookAsync(bookId, ct);
    return exported is null ? Results.NotFound() : Results.Ok(exported);
});

app.MapGet("/api/admin/export-library", async (BookImportExportService svc, CancellationToken ct) =>
    Results.Ok(await svc.ExportLibraryAsync(ct)));

app.MapPost("/api/admin/import-library", async (LibraryBackupDto backup, BookImportExportService svc, CancellationToken ct) =>
{
    await svc.ImportLibraryAsync(backup, ct);
    return Results.Ok(new { imported = true, bookCount = backup.Books.Count });
});

app.MapGet("/api/calendar/day", (string? date, string? copticDate, bool? vespers, CopticCalendarService cal) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers);
    return day is null
        ? Results.BadRequest(new { error = "Invalid copticDate format. Expected YYYY-MM-DD (e.g. 1743-04-29)." })
        : Results.Ok(day);
});

app.MapGet("/api/books/{bookId}/toc", async (
    string bookId,
    string? date,
    string? copticDate,
    bool? vespers,
    string? serviceType,
    CopticCalendarService cal,
    TocService tocService,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers);
    if (day is null)
    {
        return Results.BadRequest(new { error = "Invalid copticDate format. Expected YYYY-MM-DD." });
    }

    var toc = await tocService.GetEvaluatedTocAsync(bookId, day, serviceType, ct);
    return toc is null ? Results.NotFound() : Results.Ok(toc);
});

app.MapGet("/api/calendar/today-readings", async (
    string? date,
    string? copticDate,
    bool? vespers,
    CopticCalendarService cal,
    TocService tocService,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers);
    if (day is null)
    {
        return Results.BadRequest(new { error = "Invalid copticDate format. Expected YYYY-MM-DD." });
    }

    var readings = await tocService.GetTodayReadingsAsync(day, ct);
    return Results.Ok(new { liturgicalDay = day, readings });
});

app.MapGet("/api/variables", async (
    string? date,
    string? copticDate,
    bool? vespers,
    CopticCalendarService cal,
    LiturgicalVariableResolver resolver,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers);
    if (day is null)
    {
        return Results.BadRequest(new { error = "Invalid copticDate format. Expected YYYY-MM-DD." });
    }

    var resolved = await resolver.ResolveAllVariablesAsync(day, null, null, ct);
    return Results.Ok(new { liturgicalDay = day, variables = resolved.Values });
});

app.MapGet("/api/profile", async (LiturgicalVariableRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetChurchProfileAsync(ct)));

app.MapPut("/api/profile", async (
    ChurchReader.Server.Data.Models.ChurchProfileEntry[] entries,
    LiturgicalVariableRepository repo,
    CancellationToken ct) =>
{
    foreach (var entry in entries)
    {
        await repo.UpsertChurchProfileEntryAsync(entry, ct);
    }
    return Results.Ok(await repo.GetChurchProfileAsync(ct));
});

app.MapGet("/api/chunks/{chunkId}/resolved", async (
    string chunkId,
    string? date,
    string? copticDate,
    bool? vespers,
    LibraryRepository library,
    CopticCalendarService cal,
    LiturgicalVariableResolver resolver,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers);
    if (day is null)
    {
        return Results.BadRequest(new { error = "Invalid copticDate format. Expected YYYY-MM-DD." });
    }

    var ctx = await library.GetChunkWithContextAsync(chunkId, ct);
    if (ctx is null)
    {
        return Results.NotFound();
    }

    var resolvedChunk = await resolver.ResolveChunkAsync(ctx.Chunk, day, null, null, ct);
    return Results.Ok(new
    {
        liturgicalDay = day,
        book = ctx.Book,
        sectionPath = ctx.SectionPath,
        chunk = resolvedChunk
    });
});

app.MapFallbackToFile("index.html");

app.Run();

static LiturgicalDayInfo? ResolveLiturgicalDay(
    CopticCalendarService cal,
    string? date,
    string? copticDate,
    bool? vespers)
{
    if (!string.IsNullOrWhiteSpace(copticDate))
    {
        return CopticDate.TryParseIso(copticDate, out var parsedCoptic)
            ? cal.GetLiturgicalDayForCopticDate(parsedCoptic)
            : null;
    }

    var targetDate = !string.IsNullOrWhiteSpace(date) && DateOnly.TryParse(date, out var parsed)
        ? parsed
        : DateOnly.FromDateTime(DateTime.Now);

    return cal.GetLiturgicalDay(targetDate, vespers ?? false);
}

public partial class Program;
