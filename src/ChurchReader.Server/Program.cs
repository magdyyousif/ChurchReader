using System.Text.Json.Serialization;
using ChurchReader.Server.Auth;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Search;
using ChurchReader.Server.Data.Seed;
using ChurchReader.Server.Hubs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

var isWindowsService = WindowsServiceHelpers.IsWindowsService();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = isWindowsService ? AppContext.BaseDirectory : null
});

if (isWindowsService)
{
    builder.Host.UseWindowsService(options =>
    {
        options.ServiceName = "ChurchReader";
    });
}

builder.Services.Configure<ChurchReaderOptions>(
    builder.Configuration.GetSection(ChurchReaderOptions.SectionName));
builder.Services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
builder.Services.AddSingleton<DatabaseMigrator>();
builder.Services.AddSingleton<LibraryRepository>();
builder.Services.AddSingleton<PlaylistRepository>();
builder.Services.AddSingleton<LiveStateRepository>();
builder.Services.AddSingleton<LiturgicalVariableRepository>();
builder.Services.AddSingleton<SearchRepository>();
builder.Services.AddSingleton<BookImportExportService>();
builder.Services.AddSingleton<SampleLibrarySeeder>();
builder.Services.AddSingleton<CopticCalendarService>();
builder.Services.AddSingleton<LiturgicalRuleEvaluator>();
builder.Services.AddSingleton<LiturgicalVariableResolver>();
builder.Services.AddSingleton<TocService>();
builder.Services.AddSingleton<AdminAuthService>();
builder.Services.AddSingleton<ControllerLockService>();
builder.Services.AddSingleton<ReaderConnectionTracker>();
builder.Services.AddSingleton<LiveBroadcastService>();
builder.Services.AddSingleton<ContentEditorService>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ChurchReader.Admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            OnRedirectToLogin = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            },
            OnRedirectToAccessDenied = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", policy => policy.RequireRole("Admin"));

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSignalR().AddJsonProtocol(options =>
{
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

app.Services.GetRequiredService<DatabaseMigrator>().Migrate();
// Eagerly initialize LiveBroadcastService so ControllerLockService event hook is active from boot
app.Services.GetRequiredService<LiveBroadcastService>();

var opts = app.Services.GetRequiredService<IOptions<ChurchReaderOptions>>().Value;
if (args.Contains("--seed", StringComparer.OrdinalIgnoreCase) || opts.SeedOnStartup)
{
    await app.Services.GetRequiredService<SampleLibrarySeeder>().SeedAsync();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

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

app.MapPost("/api/auth/login", async (
    LoginRequest req,
    HttpContext http,
    AdminAuthService authService,
    ControllerLockService lockService,
    CancellationToken ct) =>
{
    var clientKey = http.Connection.RemoteIpAddress?.ToString() ?? "local";
    if (authService.IsRateLimited(clientKey))
    {
        return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }

    if (!authService.VerifyPin(req.Pin, clientKey))
    {
        return Results.Unauthorized();
    }

    var controllerId = Guid.NewGuid().ToString("N");
    var deviceName = string.IsNullOrWhiteSpace(req.DeviceName)
        ? "Admin Controller"
        : req.DeviceName.Trim();

    var principal = AdminAuthService.CreatePrincipal(controllerId, deviceName);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);

    var state = await lockService.ClaimIfUnoccupiedAsync(controllerId, deviceName, ct);
    var isActive = string.Equals(state.ActiveControllerId, controllerId, StringComparison.Ordinal);

    return Results.Ok(new AuthStatusResponse(
        Authenticated: true,
        ControllerId: controllerId,
        ControllerName: deviceName,
        IsActiveController: isActive,
        ActiveControllerId: state.ActiveControllerId,
        ActiveControllerName: state.ActiveControllerName));
});

app.MapPost("/api/auth/logout", async (
    HttpContext http,
    ControllerLockService lockService,
    CancellationToken ct) =>
{
    var (controllerId, _) = AdminAuthService.ExtractController(http.User);
    if (!string.IsNullOrEmpty(controllerId))
    {
        await lockService.ReleaseControlAsync(controllerId, ct);
    }

    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Ok(new { loggedOut = true });
});

app.MapGet("/api/auth/me", async (
    HttpContext http,
    ControllerLockService lockService,
    CancellationToken ct) =>
{
    var (controllerId, controllerName) = AdminAuthService.ExtractController(http.User);
    var (isActive, state) = await lockService.CheckActiveControllerAsync(controllerId, ct);

    return Results.Ok(new AuthStatusResponse(
        Authenticated: !string.IsNullOrEmpty(controllerId),
        ControllerId: controllerId,
        ControllerName: controllerName,
        IsActiveController: isActive,
        ActiveControllerId: state.ActiveControllerId,
        ActiveControllerName: state.ActiveControllerName));
});

app.MapPost("/api/admin/take-over", async (
    HttpContext http,
    ControllerLockService lockService,
    CancellationToken ct) =>
{
    var (controllerId, controllerName) = AdminAuthService.ExtractController(http.User);
    if (string.IsNullOrEmpty(controllerId))
    {
        return Results.Unauthorized();
    }

    var state = await lockService.TakeOverControlAsync(controllerId, controllerName ?? "Admin Controller", ct);
    return Results.Ok(new AuthStatusResponse(
        Authenticated: true,
        ControllerId: controllerId,
        ControllerName: controllerName,
        IsActiveController: true,
        ActiveControllerId: state.ActiveControllerId,
        ActiveControllerName: state.ActiveControllerName));
}).RequireAuthorization("Admin");

app.MapPost("/api/admin/live/verify-control", () => Results.Ok(new { active = true }))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapGet("/api/live", async (LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.BuildSnapshotAsync(ct)));

app.MapGet("/api/pins", async (LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.GetQuickPinsAsync(ct)));

app.MapGet("/api/sections/{sectionId}/first-chunk", async (
    string sectionId,
    LiveBroadcastService live,
    CancellationToken ct) =>
{
    var resolved = await live.ResolveFirstChunkInSectionAsync(sectionId, ct);
    return resolved is null
        ? Results.NotFound()
        : Results.Ok(new { sectionId = resolved.Value.SectionId, chunkId = resolved.Value.ChunkId, label = resolved.Value.Label });
});

app.MapGet("/api/sections/{sectionId}/stream", async (
    string sectionId,
    LiveBroadcastService live,
    CancellationToken ct) =>
{
    var stream = await live.GetSectionBlockStreamAsync(sectionId, ct);
    return stream is null ? Results.NotFound() : Results.Ok(stream);
});

app.MapGet("/api/sections/{sectionId}/commentary", async (
    string sectionId,
    LibraryRepository repo,
    CancellationToken ct) =>
{
    var sec = await repo.GetSectionByIdAsync(sectionId, ct);
    return sec is null
        ? Results.NotFound()
        : Results.Ok(new
        {
            sectionId = sec.Id,
            titleEn = sec.TitleEn,
            titleAr = sec.TitleAr,
            commentaryEn = sec.CommentaryEn,
            commentaryAr = sec.CommentaryAr
        });
});

app.MapPost("/api/admin/live/window", async (
    SetLiveWindowRequest req,
    LiveBroadcastService live,
    CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await live.SetActiveWindowAsync(req, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
}).RequireAuthorization("Admin").AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/navigate", async (NavigateRequest req, LiveBroadcastService live, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await live.NavigateToChunkAsync(req.ChunkId, ct));
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound(new { error = $"Chunk '{req.ChunkId}' not found." });
    }
}).RequireAuthorization("Admin").AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/next", async (LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.StepAsync(+1, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/prev", async (LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.StepAsync(-1, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/next-section", async (LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.StepSectionAsync(+1, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/prev-section", async (LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.StepSectionAsync(-1, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/mode", async (SetModeRequest req, LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.SetModeAsync(req.Mode, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/theme", async (SetThemeRequest req, LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.SetThemeAsync(req.Theme, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/silent-prayers", async (SetSilentPrayersRequest req, LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.SetShowSilentPrayersAsync(req.ShowSilentPrayers, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/instructions", async (SetInstructionsRequest req, LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.SetShowInstructionsAsync(req.ShowInstructions, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/calendar", async (SetCalendarOverrideRequest req, LiveBroadcastService live, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await live.SetCalendarOverrideAsync(
            req.CopticDateOverride,
            req.UseVespersNextDay,
            req.SeasonOverride,
            req.DayOfWeekOverride,
            ct));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin").AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/variables", async (SetVariableOverridesRequest req, LiveBroadcastService live, CancellationToken ct) =>
    Results.Ok(await live.SetVariableOverridesAsync(req.Overrides, ct)))
    .RequireAuthorization("Admin")
    .AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapGet("/api/playlists", async (PlaylistRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetPlaylistsAsync(ct)));

app.MapGet("/api/playlists/{id}", async (string id, PlaylistRepository repo, CancellationToken ct) =>
{
    var pl = await repo.GetPlaylistWithItemsAsync(id, ct);
    return pl is null ? Results.NotFound() : Results.Ok(pl);
});

app.MapPost("/api/admin/playlists", async (UpsertPlaylistRequest req, PlaylistRepository repo, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await repo.UpsertPlaylistAsync(req, ct));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/playlists/{id}", async (string id, UpsertPlaylistRequest req, PlaylistRepository repo, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await repo.UpsertPlaylistAsync(req with { Id = id }, ct));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin");

app.MapDelete("/api/admin/playlists/{id}", async (string id, PlaylistRepository repo, LiveBroadcastService live, CancellationToken ct) =>
{
    var deleted = await repo.DeletePlaylistAsync(id, ct);
    if (!deleted) return Results.NotFound();
    await live.BroadcastCurrentSnapshotAsync(ct);
    return Results.Ok(new { deleted = true });
}).RequireAuthorization("Admin");

app.MapPost("/api/admin/live/playlist", async (SetActivePlaylistRequest req, LiveBroadcastService live, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await live.SetActivePlaylistAsync(req.PlaylistId, req.JumpToStart, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
}).RequireAuthorization("Admin").AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapPost("/api/admin/live/start-book", async (StartBookFlowRequest req, LiveBroadcastService live, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await live.StartBookFlowAsync(req.BookId, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin").AddEndpointFilter<ActiveControllerEndpointFilter>();

app.MapGet("/api/books/{bookId}/flow", async (
    string bookId,
    string? date,
    string? copticDate,
    bool? vespers,
    string? seasonOverride,
    string? dayOfWeekOverride,
    CopticCalendarService cal,
    LibraryRepository library,
    LiveStateRepository liveStateRepo,
    LiveBroadcastService live,
    CancellationToken ct) =>
{
    var book = await library.GetBookByIdAsync(bookId, ct);
    if (book is null) return Results.NotFound();

    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers, seasonOverride, dayOfWeekOverride);
    if (day is null) return Results.BadRequest(new { error = "Invalid copticDate format." });

    var state = await liveStateRepo.GetAsync(ct);
    var seq = await live.BuildBookFlowSequenceAsync(bookId, day, state.ShowSilentPrayers, state.ShowInstructions, null, ct);
    return Results.Ok(new
    {
        bookId,
        bookTitleEn = book.TitleEn,
        liturgicalDay = day,
        totalChunks = seq.Count,
        firstChunkId = seq.FirstOrDefault(),
        lastChunkId = seq.LastOrDefault()
    });
});

app.MapGet("/api/admin/chunks/{chunkId}", async (string chunkId, ContentEditorService editor, CancellationToken ct) =>
{
    var dto = await editor.GetEditableChunkAsync(chunkId, ct);
    return dto is null ? Results.NotFound() : Results.Ok(dto);
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/chunks/{chunkId}", async (string chunkId, UpdateChunkRequest req, ContentEditorService editor, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await editor.UpdateChunkAsync(chunkId, req, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin");

app.MapPost("/api/admin/chunks/{chunkId}/split", async (string chunkId, SplitChunkRequest req, ContentEditorService editor, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await editor.SplitChunkAsync(chunkId, req, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin");

app.MapPost("/api/admin/chunks/{chunkId}/merge-next", async (string chunkId, ContentEditorService editor, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await editor.MergeWithNextChunkAsync(chunkId, ct));
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireAuthorization("Admin");

app.MapHub<ReaderHub>("/hubs/reader");

app.MapPost("/api/admin/import-book", async (BookPackageDto package, BookImportExportService svc, CancellationToken ct) =>
{
    await svc.ImportBookAsync(package, ct);
    return Results.Ok(new { imported = true, bookId = package.Book.Id });
}).RequireAuthorization("Admin");

app.MapGet("/api/admin/export-book/{bookId}", async (string bookId, BookImportExportService svc, CancellationToken ct) =>
{
    var exported = await svc.ExportBookAsync(bookId, ct);
    return exported is null ? Results.NotFound() : Results.Ok(exported);
}).RequireAuthorization("Admin");

app.MapGet("/api/admin/export-library", async (BookImportExportService svc, CancellationToken ct) =>
    Results.Ok(await svc.ExportLibraryAsync(ct))).RequireAuthorization("Admin");

app.MapPost("/api/admin/import-library", async (LibraryBackupDto backup, BookImportExportService svc, CancellationToken ct) =>
{
    await svc.ImportLibraryAsync(backup, ct);
    return Results.Ok(new { imported = true, bookCount = backup.Books.Count });
}).RequireAuthorization("Admin");

app.MapGet("/api/calendar/seasons", () => Results.Ok(new
{
    seasons = CopticSeasonCatalog.Seasons,
    agriculturalPeriods = CopticSeasonCatalog.AgriculturalPeriods
}));

app.MapGet("/api/calendar/day", (string? date, string? copticDate, bool? vespers, string? seasonOverride, string? dayOfWeekOverride, CopticCalendarService cal) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers, seasonOverride, dayOfWeekOverride);
    return day is null
        ? Results.BadRequest(new { error = "Invalid copticDate format. Expected YYYY-MM-DD (e.g. 1743-04-29)." })
        : Results.Ok(day);
});

app.MapGet("/api/books/{bookId}/toc", async (
    string bookId,
    string? date,
    string? copticDate,
    bool? vespers,
    string? seasonOverride,
    string? dayOfWeekOverride,
    string? serviceType,
    CopticCalendarService cal,
    TocService tocService,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers, seasonOverride, dayOfWeekOverride);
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
    string? seasonOverride,
    string? dayOfWeekOverride,
    CopticCalendarService cal,
    TocService tocService,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers, seasonOverride, dayOfWeekOverride);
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
    string? seasonOverride,
    string? dayOfWeekOverride,
    CopticCalendarService cal,
    LiturgicalVariableResolver resolver,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers, seasonOverride, dayOfWeekOverride);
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
    LiveStateRepository liveStateRepo,
    LiveBroadcastService broadcast,
    CancellationToken ct) =>
{
    foreach (var entry in entries)
    {
        await repo.UpsertChurchProfileEntryAsync(entry, ct);
    }
    await liveStateRepo.UpdateAsync(s => s, ct);
    await broadcast.BroadcastCurrentSnapshotAsync(ct);
    return Results.Ok(await repo.GetChurchProfileAsync(ct));
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/variables/{key}/options/{optionId}", async (
    string key,
    string optionId,
    ChurchReader.Server.Data.Models.LiturgicalVariableOptionRecord opt,
    LiturgicalVariableRepository repo,
    LiveStateRepository liveStateRepo,
    LiveBroadcastService broadcast,
    CancellationToken ct) =>
{
    await repo.UpdateVariableOptionAsync(opt with { Id = optionId, VariableKey = key }, ct);
    await liveStateRepo.UpdateAsync(s => s, ct);
    await broadcast.BroadcastCurrentSnapshotAsync(ct);
    return Results.Ok(new { updated = true });
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/sections/{sectionId}/pin", async (
    string sectionId,
    SetSectionPinRequest req,
    LibraryRepository repo,
    CancellationToken ct) =>
{
    var ok = await repo.SetSectionPinAsync(sectionId, req.IsPinnedQuickJump, ct);
    return ok ? Results.Ok(new { sectionId, req.IsPinnedQuickJump }) : Results.NotFound();
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/sections/{sectionId}/rule", async (
    string sectionId,
    SetSectionRuleRequest req,
    LibraryRepository repo,
    LiveStateRepository liveStateRepo,
    LiveBroadcastService broadcast,
    CancellationToken ct) =>
{
    var ok = await repo.SetSectionRuleAsync(sectionId, req.LiturgicalRuleJson, ct);
    if (!ok) return Results.NotFound();
    await liveStateRepo.UpdateAsync(s => s, ct);
    await broadcast.BroadcastCurrentSnapshotAsync(ct);
    return Results.Ok(new { sectionId, liturgicalRuleJson = string.IsNullOrWhiteSpace(req.LiturgicalRuleJson) ? null : req.LiturgicalRuleJson.Trim() });
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/sections/{sectionId}/skip", async (
    string sectionId,
    SetSectionSkipRequest req,
    LibraryRepository repo,
    LiveStateRepository liveStateRepo,
    LiveBroadcastService broadcast,
    CancellationToken ct) =>
{
    var ok = await repo.SetSectionSkippedAsync(sectionId, req.IsSkipped, ct);
    if (!ok) return Results.NotFound();
    await liveStateRepo.UpdateAsync(s => s, ct);
    await broadcast.BroadcastCurrentSnapshotAsync(ct);
    return Results.Ok(new { sectionId, isSkipped = req.IsSkipped });
}).RequireAuthorization("Admin");

app.MapPut("/api/admin/sections/{sectionId}/commentary", async (
    string sectionId,
    SetSectionCommentaryRequest req,
    LibraryRepository repo,
    LiveStateRepository liveStateRepo,
    LiveBroadcastService broadcast,
    CancellationToken ct) =>
{
    var ok = await repo.SetSectionCommentaryAsync(sectionId, req.CommentaryEn, req.CommentaryAr, ct);
    if (!ok) return Results.NotFound();
    await liveStateRepo.UpdateAsync(s => s, ct);
    await broadcast.BroadcastCurrentSnapshotAsync(ct);
    var updated = await repo.GetSectionByIdAsync(sectionId, ct);
    return Results.Ok(new
    {
        sectionId,
        titleEn = updated?.TitleEn,
        titleAr = updated?.TitleAr,
        commentaryEn = updated?.CommentaryEn,
        commentaryAr = updated?.CommentaryAr
    });
}).RequireAuthorization("Admin");

app.MapGet("/api/chunks/{chunkId}/resolved", async (
    string chunkId,
    string? date,
    string? copticDate,
    bool? vespers,
    string? seasonOverride,
    string? dayOfWeekOverride,
    LibraryRepository library,
    CopticCalendarService cal,
    LiturgicalVariableResolver resolver,
    CancellationToken ct) =>
{
    var day = ResolveLiturgicalDay(cal, date, copticDate, vespers, seasonOverride, dayOfWeekOverride);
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
    bool? vespers,
    string? seasonOverride = null,
    string? dayOfWeekOverride = null)
{
    LiturgicalDayInfo? day;
    if (!string.IsNullOrWhiteSpace(copticDate))
    {
        day = CopticDate.TryParseIso(copticDate, out var parsedCoptic)
            ? cal.GetLiturgicalDayForCopticDate(parsedCoptic)
            : null;
    }
    else
    {
        var targetDate = !string.IsNullOrWhiteSpace(date) && DateOnly.TryParse(date, out var parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTime.Now);

        day = cal.GetLiturgicalDay(targetDate, vespers ?? false);
    }

    if (day is null) return null;
    var withSeason = cal.ApplySeasonOverride(day, seasonOverride);
    return cal.ApplyDayOfWeekOverride(withSeason, dayOfWeekOverride);
}

public partial class Program;
