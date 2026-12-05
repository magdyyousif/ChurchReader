using System.Text.Json;
using ChurchReader.Server.Auth;
using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;
using Microsoft.AspNetCore.SignalR;

namespace ChurchReader.Server.Hubs;

public sealed class LiveBroadcastService
{
    public const string LiveStateUpdatedEvent = "LiveStateUpdated";
    public const string ReaderCountUpdatedEvent = "ReaderCountUpdated";
    public const string ControlTransferredEvent = "ControlTransferred";

    private readonly LiveStateRepository _liveStateRepo;
    private readonly LibraryRepository _libraryRepo;
    private readonly PlaylistRepository _playlistRepo;
    private readonly LiturgicalVariableRepository _variableRepo;
    private readonly CopticCalendarService _calendar;
    private readonly LiturgicalVariableResolver _variableResolver;
    private readonly TocService _tocService;
    private readonly ReaderConnectionTracker _tracker;
    private readonly IHubContext<ReaderHub> _hubContext;

    public LiveBroadcastService(
        LiveStateRepository liveStateRepo,
        LibraryRepository libraryRepo,
        PlaylistRepository playlistRepo,
        LiturgicalVariableRepository variableRepo,
        CopticCalendarService calendar,
        LiturgicalVariableResolver variableResolver,
        TocService tocService,
        ReaderConnectionTracker tracker,
        ControllerLockService lockService,
        IHubContext<ReaderHub> hubContext)
    {
        _liveStateRepo = liveStateRepo;
        _libraryRepo = libraryRepo;
        _playlistRepo = playlistRepo;
        _variableRepo = variableRepo;
        _calendar = calendar;
        _variableResolver = variableResolver;
        _tocService = tocService;
        _tracker = tracker;
        _hubContext = hubContext;

        lockService.OnControlTransferred += HandleControlTransferredAsync;
    }

    public async Task<LiveStatePayload> BuildSnapshotAsync(CancellationToken ct = default)
    {
        var state = await _liveStateRepo.GetAsync(ct);
        var day = ResolveActiveDay(state);
        var overrides = LiturgicalVariableResolver.ParseOverridesJson(state.VariableOverridesJson)
                        ?? new Dictionary<string, string>();

        var profile = await _variableRepo.GetChurchProfileAsync(ct);
        var churchTitleEntry = profile.FirstOrDefault(p => string.Equals(p.Key, "ChurchTitle", StringComparison.OrdinalIgnoreCase));
        var churchTitle = new MultilingualTitle(
            En: string.IsNullOrWhiteSpace(churchTitleEntry?.ValueEn) ? "ChurchReader" : churchTitleEntry.ValueEn,
            Cop: churchTitleEntry?.ValueCop,
            Ar: churchTitleEntry?.ValueAr);

        string? bookId = null;
        MultilingualTitle? bookTitle = null;
        List<MultilingualTitle> breadcrumb = [];
        ResolvedChunkPayload? resolvedChunk = null;
        string? prevChunkId = null;
        string? nextChunkId = null;
        NextChunkPreview? nextPreview = null;

        if (!string.IsNullOrEmpty(state.ActiveChunkId))
        {
            var ctx = await _libraryRepo.GetChunkWithContextAsync(state.ActiveChunkId, ct);
            if (ctx is not null)
            {
                bookId = ctx.Book.Id;
                bookTitle = new MultilingualTitle(ctx.Book.TitleEn, ctx.Book.TitleCop, ctx.Book.TitleAr);
                breadcrumb = ctx.SectionPath
                    .Select(s => new MultilingualTitle(s.TitleEn, s.TitleCop, s.TitleAr))
                    .ToList();

                resolvedChunk = await _variableResolver.ResolveChunkAsync(ctx.Chunk, day, overrides, null, ct);

                var (prevId, nextId) = await ComputeAdjacentChunksAsync(
                    ctx.Book.Id,
                    ctx.Chunk.Id,
                    state.ActivePlaylistId,
                    day,
                    state.ShowSilentPrayers,
                    state.ShowInstructions,
                    ct);
                prevChunkId = prevId;
                nextChunkId = nextId;

                if (!string.IsNullOrEmpty(nextId))
                {
                    nextPreview = await BuildNextPreviewAsync(nextId, day, overrides, ct);
                }
            }
        }

        string? activePlaylistName = null;
        if (!string.IsNullOrWhiteSpace(state.ActivePlaylistId))
        {
            var pl = await _playlistRepo.GetPlaylistWithItemsAsync(state.ActivePlaylistId, ct);
            activePlaylistName = pl?.Playlist.Name;
        }

        return new LiveStatePayload(
            Revision: state.Revision,
            Mode: state.Mode,
            Theme: state.Theme,
            ChurchTitle: churchTitle,
            CopticDateOverride: state.CopticDateOverride,
            UseVespersNextDay: state.UseVespersNextDay,
            VariableOverrides: overrides,
            LiturgicalDay: day,
            ActivePlaylistId: state.ActivePlaylistId,
            ActivePlaylistName: activePlaylistName,
            BookId: bookId,
            BookTitle: bookTitle,
            SectionBreadcrumb: breadcrumb,
            Chunk: resolvedChunk,
            PrevChunkId: prevChunkId,
            NextChunkId: nextChunkId,
            NextChunkPreview: nextPreview,
            ActiveControllerId: state.ActiveControllerId,
            ActiveControllerName: state.ActiveControllerName,
            ConnectedReaderCount: _tracker.ReaderCount,
            UpdatedAt: state.UpdatedAt,
            ShowSilentPrayers: state.ShowSilentPrayers,
            ShowInstructions: state.ShowInstructions);
    }

    public async Task<LiveStatePayload> NavigateToChunkAsync(string chunkId, CancellationToken ct = default)
    {
        var exists = await _libraryRepo.GetChunkByIdAsync(chunkId, ct);
        if (exists is null)
        {
            throw new KeyNotFoundException($"Chunk '{chunkId}' not found.");
        }

        await _liveStateRepo.UpdateAsync(s => s with
        {
            ActiveChunkId = chunkId,
            Mode = "Reading"
        }, ct);

        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> StepAsync(int delta, CancellationToken ct = default)
    {
        var snapshot = await BuildSnapshotAsync(ct);
        var targetId = delta >= 0 ? snapshot.NextChunkId : snapshot.PrevChunkId;
        if (string.IsNullOrEmpty(targetId))
        {
            return snapshot;
        }

        return await NavigateToChunkAsync(targetId, ct);
    }

    public async Task<LiveStatePayload> SetModeAsync(string mode, CancellationToken ct = default)
    {
        var normalized = string.Equals(mode, "Standby", StringComparison.OrdinalIgnoreCase)
            ? "Standby"
            : "Reading";

        await _liveStateRepo.UpdateAsync(s => s with { Mode = normalized }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetThemeAsync(string theme, CancellationToken ct = default)
    {
        var normalized = string.Equals(theme, "warm-light", StringComparison.OrdinalIgnoreCase)
            ? "warm-light"
            : "warm-dark";

        await _liveStateRepo.UpdateAsync(s => s with { Theme = normalized }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetShowSilentPrayersAsync(bool showSilentPrayers, CancellationToken ct = default)
    {
        await _liveStateRepo.UpdateAsync(s => s with { ShowSilentPrayers = showSilentPrayers }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetShowInstructionsAsync(bool showInstructions, CancellationToken ct = default)
    {
        await _liveStateRepo.UpdateAsync(s => s with { ShowInstructions = showInstructions }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetCalendarOverrideAsync(
        string? copticDateOverride,
        bool useVespersNextDay,
        CancellationToken ct = default)
    {
        string? validated = null;
        if (!string.IsNullOrWhiteSpace(copticDateOverride))
        {
            if (!CopticDate.TryParseIso(copticDateOverride, out var parsed))
            {
                throw new ArgumentException("Invalid copticDateOverride. Expected YYYY-MM-DD (e.g. 1741-04-29).");
            }
            validated = parsed.IsoKey;
        }

        await _liveStateRepo.UpdateAsync(s => s with
        {
            CopticDateOverride = validated,
            UseVespersNextDay = useVespersNextDay
        }, ct);

        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetVariableOverridesAsync(
        IReadOnlyDictionary<string, string>? overrides,
        CancellationToken ct = default)
    {
        var cleaned = overrides?
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

        var json = cleaned is { Count: > 0 } ? JsonSerializer.Serialize(cleaned) : null;
        await _liveStateRepo.UpdateAsync(s => s with { VariableOverridesJson = json }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetActivePlaylistAsync(
        string? playlistId,
        bool jumpToStart = true,
        CancellationToken ct = default)
    {
        string? nextChunkId = null;
        if (!string.IsNullOrWhiteSpace(playlistId))
        {
            var pl = await _playlistRepo.GetPlaylistWithItemsAsync(playlistId, ct)
                     ?? throw new KeyNotFoundException($"Playlist '{playlistId}' not found.");
            if (jumpToStart)
            {
                var currentState = await _liveStateRepo.GetAsync(ct);
                var ordered = await _playlistRepo.GetOrderedChunkRefsAsync(pl.Playlist.Id, ct);
                nextChunkId = ordered
                    .FirstOrDefault(c =>
                        (currentState.ShowSilentPrayers || !c.IsInaudible) &&
                        (currentState.ShowInstructions || !c.IsInstructionOnly))
                    .Id ?? ordered.FirstOrDefault().Id;
            }
        }

        await _liveStateRepo.UpdateAsync(s => s with
        {
            ActivePlaylistId = string.IsNullOrWhiteSpace(playlistId) ? null : playlistId,
            ActiveChunkId = nextChunkId ?? s.ActiveChunkId,
            Mode = nextChunkId is not null ? "Reading" : s.Mode
        }, ct);

        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> BroadcastCurrentSnapshotAsync(CancellationToken ct = default)
    {
        var snapshot = await BuildSnapshotAsync(ct);
        await _hubContext.Clients.All.SendAsync(LiveStateUpdatedEvent, snapshot, ct);
        return snapshot;
    }

    public async Task<IReadOnlyList<QuickPinItem>> GetQuickPinsAsync(CancellationToken ct = default)
    {
        var state = await _liveStateRepo.GetAsync(ct);
        var pinned = await _libraryRepo.GetPinnedSectionsAsync(ct);
        var items = new List<QuickPinItem>(pinned.Count);
        foreach (var sec in pinned)
        {
            var chunks = await _libraryRepo.GetChunksBySectionAsync(sec.Id, ct);
            var first = chunks.FirstOrDefault(c =>
                            (state.ShowSilentPrayers || !c.IsInaudible) &&
                            (state.ShowInstructions || !TocService.IsInstructionOnlyBlocksJson(c.BlocksJson)))
                        ?? chunks.FirstOrDefault();
            items.Add(new QuickPinItem(
                SectionId: sec.Id,
                BookId: sec.BookId,
                TitleEn: sec.TitleEn,
                TitleAr: sec.TitleAr,
                TitleCop: sec.TitleCop,
                FirstChunkId: first?.Id));
        }
        return items;
    }

    private async Task HandleControlTransferredAsync(ControlTransferEvent ev)
    {
        await _hubContext.Clients.Group(ReaderHub.AdminsGroup).SendAsync(ControlTransferredEvent, ev);
        await BroadcastCurrentSnapshotAsync();
    }

    private LiturgicalDayInfo ResolveActiveDay(LiveStateRecord state)
    {
        if (!string.IsNullOrWhiteSpace(state.CopticDateOverride) &&
            CopticDate.TryParseIso(state.CopticDateOverride, out var parsedCoptic))
        {
            return _calendar.GetLiturgicalDayForCopticDate(parsedCoptic);
        }

        return _calendar.GetLiturgicalDay(DateOnly.FromDateTime(DateTime.Now), state.UseVespersNextDay);
    }

    private async Task<(string? PrevId, string? NextId)> ComputeAdjacentChunksAsync(
        string bookId,
        string activeChunkId,
        string? activePlaylistId,
        LiturgicalDayInfo day,
        bool showSilentPrayers,
        bool showInstructions,
        CancellationToken ct)
    {
        var sequence = new List<string>();

        if (!string.IsNullOrWhiteSpace(activePlaylistId))
        {
            var playlistChunks = await _playlistRepo.GetOrderedChunkRefsAsync(activePlaylistId, ct);
            foreach (var (id, isInaudible, isInstructionOnly) in playlistChunks)
            {
                var allowed = (showSilentPrayers || !isInaudible) && (showInstructions || !isInstructionOnly);
                if (allowed || id == activeChunkId)
                {
                    sequence.Add(id);
                }
            }
        }
        else
        {
            var toc = await _tocService.GetEvaluatedTocAsync(bookId, day, null, ct);
            if (toc is not null)
            {
                void Collect(IReadOnlyList<TocSectionNode> nodes)
                {
                    foreach (var node in nodes)
                    {
                        var containsActive = node.Chunks.Any(c => c.Id == activeChunkId);
                        var includeSection = node.IsSelectedForSlot || containsActive;

                        if (includeSection)
                        {
                            foreach (var ch in node.Chunks)
                            {
                                var audibleAllowed = showSilentPrayers || !ch.IsInaudible;
                                var instructionAllowed = showInstructions || !ch.IsInstructionOnly;
                                if ((ch.MatchesActiveDate && audibleAllowed && instructionAllowed) || ch.Id == activeChunkId)
                                {
                                    sequence.Add(ch.Id);
                                }
                            }
                        }

                        Collect(node.Children);
                    }
                }

                Collect(toc.Sections);
            }
        }

        var idx = sequence.IndexOf(activeChunkId);
        if (idx < 0)
        {
            return (null, null);
        }

        var prevId = idx > 0 ? sequence[idx - 1] : null;
        var nextId = idx + 1 < sequence.Count ? sequence[idx + 1] : null;
        return (prevId, nextId);
    }

    private async Task<NextChunkPreview?> BuildNextPreviewAsync(
        string chunkId,
        LiturgicalDayInfo day,
        IReadOnlyDictionary<string, string> overrides,
        CancellationToken ct)
    {
        var ctx = await _libraryRepo.GetChunkWithContextAsync(chunkId, ct);
        if (ctx is null) return null;

        var resolved = await _variableResolver.ResolveChunkAsync(ctx.Chunk, day, overrides, null, ct);
        var firstVerse = resolved.Blocks.FirstOrDefault(b => b.Type is "verse" or "refrain")
                         ?? resolved.Blocks.FirstOrDefault();

        return new NextChunkPreview(
            Id: ctx.Chunk.Id,
            Label: ctx.Chunk.Label,
            SpeakerRole: ctx.Chunk.SpeakerRole,
            SectionTitleEn: ctx.SectionPath.LastOrDefault()?.TitleEn ?? ctx.Book.TitleEn,
            FirstLineEn: Truncate(firstVerse?.En, 110),
            FirstLineAr: Truncate(firstVerse?.Ar, 110));
    }

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        return value.Length <= maxLen ? value : value[..maxLen].TrimEnd() + "…";
    }
}
