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
    private readonly LiturgicalRuleEvaluator _ruleEvaluator;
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
        LiturgicalRuleEvaluator ruleEvaluator,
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
        _ruleEvaluator = ruleEvaluator;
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
        string? prevSectionFirstChunkId = null;
        string? nextSectionFirstChunkId = null;
        string? nextSectionTitleEn = null;
        int? flowPosition = null;
        int? flowTotal = null;
        NextChunkPreview? nextPreview = null;
        List<CrossRefLinkInfo> crossRefs = [];
        ActiveWindowState? activeWindow = null;
        SectionCommentaryInfo? activeSectionCommentary = null;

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

                for (var i = ctx.SectionPath.Count - 1; i >= 0; i--)
                {
                    var sec = ctx.SectionPath[i];
                    if (!string.IsNullOrWhiteSpace(sec.CommentaryEn) || !string.IsNullOrWhiteSpace(sec.CommentaryAr))
                    {
                        activeSectionCommentary = new SectionCommentaryInfo(
                            SectionId: sec.Id,
                            SectionTitleEn: sec.TitleEn,
                            SectionTitleAr: sec.TitleAr,
                            TextEn: sec.CommentaryEn,
                            TextAr: sec.CommentaryAr);
                        break;
                    }
                }

                var (prevId, nextId, prevSecFirstId, nextSecFirstId, nextSecTitle, pos, total) = await ComputeAdjacentChunksAsync(
                    ctx.Book.Id,
                    ctx.Chunk.Id,
                    state.ActivePlaylistId,
                    day,
                    state.ShowSilentPrayers,
                    state.ShowInstructions,
                    ct);
                prevChunkId = prevId;
                nextChunkId = nextId;
                prevSectionFirstChunkId = prevSecFirstId;
                nextSectionFirstChunkId = nextSecFirstId;
                nextSectionTitleEn = nextSecTitle;
                flowPosition = pos;
                flowTotal = total;

                var parsedWindow = TryParseActiveWindow(state.ActiveWindowJson);
                if (parsedWindow is not null &&
                    string.Equals(parsedWindow.SectionId, ctx.Chunk.SectionId, StringComparison.Ordinal))
                {
                    var stream = await ResolveSectionStreamCoreAsync(ctx.Chunk.SectionId, state, day, overrides, ct);
                    if (stream is not null && stream.Items.Count > 0)
                    {
                        var start = Math.Clamp(parsedWindow.StartBlockIndex, 0, stream.Items.Count - 1);
                        var end = Math.Clamp(parsedWindow.EndBlockIndex, start, stream.Items.Count - 1);
                        var totalPages = Math.Max(1, parsedWindow.TotalPages);
                        var pageIndex = Math.Clamp(parsedWindow.PageIndex, 0, totalPages - 1);
                        activeWindow = new ActiveWindowState(stream.Section.Id, start, end, pageIndex, totalPages);

                        var slice = stream.Items.Skip(start).Take(end - start + 1).ToList();
                        var mergedTokens = new List<ResolvedTokenInfo>();
                        var seenTokenKeys = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var srcChunkId in slice.Select(x => x.SourceChunkId).Distinct(StringComparer.Ordinal))
                        {
                            if (stream.TokensByChunk.TryGetValue(srcChunkId, out var chunkTokens))
                            {
                                foreach (var tok in chunkTokens)
                                {
                                    if (seenTokenKeys.Add(tok.Key))
                                    {
                                        mergedTokens.Add(tok);
                                    }
                                }
                            }
                        }

                        var firstItem = slice[0];
                        var pageLabel = totalPages > 1
                            ? $"{stream.Section.TitleEn} · Page {pageIndex + 1}/{totalPages}"
                            : stream.Section.TitleEn;

                        resolvedChunk = new ResolvedChunkPayload(
                            Id: ctx.Chunk.Id,
                            SectionId: stream.Section.Id,
                            CanonicalOrder: ctx.Chunk.CanonicalOrder,
                            Label: pageLabel,
                            SpeakerRole: firstItem.Block.Speaker ?? ctx.Chunk.SpeakerRole,
                            IsInaudible: slice.All(x => x.IsInaudible),
                            IsSeasonal: slice.Any(x => x.IsSeasonal),
                            CrossRefSectionId: slice.Select(x => x.Block.CrossRefSectionId)
                                                   .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
                                               ?? ctx.Chunk.CrossRefSectionId,
                            Columns: stream.Columns,
                            Blocks: slice.Select(x => x.Block).ToList(),
                            ResolvedTokens: mergedTokens);

                        if (end + 1 < stream.Items.Count)
                        {
                            var nextBlockItem = stream.Items[end + 1];
                            nextPreview = new NextChunkPreview(
                                Id: nextBlockItem.SourceChunkId,
                                Label: totalPages > 1 ? $"Page {Math.Min(pageIndex + 2, totalPages)}/{totalPages}" : null,
                                SpeakerRole: nextBlockItem.Block.Speaker ?? "None",
                                SectionTitleEn: stream.Section.TitleEn,
                                FirstLineEn: Truncate(nextBlockItem.Block.En, 110),
                                FirstLineAr: Truncate(nextBlockItem.Block.Ar, 110));
                        }
                        else if (!string.IsNullOrEmpty(nextSecFirstId))
                        {
                            nextPreview = await BuildNextPreviewAsync(nextSecFirstId, day, overrides, ct);
                        }
                    }
                }

                if (resolvedChunk is null)
                {
                    resolvedChunk = await _variableResolver.ResolveChunkAsync(ctx.Chunk, day, overrides, null, ct);
                    if (!string.IsNullOrEmpty(nextId))
                    {
                        nextPreview = await BuildNextPreviewAsync(nextId, day, overrides, ct);
                    }
                }

                crossRefs = await ResolveCrossRefsAsync(resolvedChunk, day, ct);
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
            ShowInstructions: state.ShowInstructions,
            SeasonOverride: state.SeasonOverride,
            DayOfWeekOverride: state.DayOfWeekOverride,
            CrossRefs: crossRefs,
            FlowPosition: flowPosition,
            FlowTotal: flowTotal,
            PrevSectionFirstChunkId: prevSectionFirstChunkId,
            NextSectionFirstChunkId: nextSectionFirstChunkId,
            NextSectionTitleEn: nextSectionTitleEn,
            ActiveWindow: activeWindow,
            ActiveSectionCommentary: activeSectionCommentary);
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
            ActiveWindowJson = null,
            Mode = "Reading"
        }, ct);

        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<SectionBlockStreamResponse?> GetSectionBlockStreamAsync(
        string sectionId,
        CancellationToken ct = default)
    {
        var state = await _liveStateRepo.GetAsync(ct);
        var day = ResolveActiveDay(state);
        var overrides = LiturgicalVariableResolver.ParseOverridesJson(state.VariableOverridesJson)
                        ?? new Dictionary<string, string>();

        var stream = await ResolveSectionStreamCoreAsync(sectionId, state, day, overrides, ct);
        if (stream is null) return null;

        var (prevSecId, nextSecId, prevSecFirstId, nextSecFirstId, nextSecTitle) = await ComputeAdjacentSectionsAsync(
            stream.Section.BookId,
            stream.Section.Id,
            state.ActivePlaylistId,
            day,
            state.ShowSilentPrayers,
            state.ShowInstructions,
            ct);

        return new SectionBlockStreamResponse(
            BookId: stream.Section.BookId,
            SectionId: stream.Section.Id,
            SectionTitleEn: stream.Section.TitleEn,
            SectionTitleAr: stream.Section.TitleAr,
            Columns: stream.Columns,
            Blocks: stream.Items,
            PrevSectionId: prevSecId,
            NextSectionId: nextSecId,
            PrevSectionFirstChunkId: prevSecFirstId,
            NextSectionFirstChunkId: nextSecFirstId,
            NextSectionTitleEn: nextSecTitle);
    }

    public async Task<LiveStatePayload> SetActiveWindowAsync(
        SetLiveWindowRequest req,
        CancellationToken ct = default)
    {
        var state = await _liveStateRepo.GetAsync(ct);
        var day = ResolveActiveDay(state);
        var overrides = LiturgicalVariableResolver.ParseOverridesJson(state.VariableOverridesJson)
                        ?? new Dictionary<string, string>();

        var stream = await ResolveSectionStreamCoreAsync(req.SectionId, state, day, overrides, ct)
                     ?? throw new KeyNotFoundException($"Section '{req.SectionId}' not found.");

        if (stream.Items.Count == 0)
        {
            return await BuildSnapshotAsync(ct);
        }

        var start = Math.Clamp(req.StartBlockIndex, 0, stream.Items.Count - 1);
        var end = Math.Clamp(req.EndBlockIndex, start, stream.Items.Count - 1);
        var totalPages = Math.Max(1, req.TotalPages);
        var pageIndex = Math.Clamp(req.PageIndex, 0, totalPages - 1);

        var anchorChunkId = !string.IsNullOrWhiteSpace(req.SourceChunkId)
            ? req.SourceChunkId
            : stream.Items[start].SourceChunkId;

        var win = new ActiveWindowState(stream.Section.Id, start, end, pageIndex, totalPages);
        var winJson = JsonSerializer.Serialize(win);

        await _liveStateRepo.UpdateAsync(s => s with
        {
            ActiveChunkId = anchorChunkId,
            ActiveWindowJson = winJson,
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

    public async Task<LiveStatePayload> StepSectionAsync(int delta, CancellationToken ct = default)
    {
        var snapshot = await BuildSnapshotAsync(ct);
        var targetId = delta >= 0 ? snapshot.NextSectionFirstChunkId : snapshot.PrevSectionFirstChunkId;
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
        await _liveStateRepo.UpdateAsync(s => s with { ShowSilentPrayers = showSilentPrayers, ActiveWindowJson = null }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetShowInstructionsAsync(bool showInstructions, CancellationToken ct = default)
    {
        await _liveStateRepo.UpdateAsync(s => s with { ShowInstructions = showInstructions, ActiveWindowJson = null }, ct);
        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public async Task<LiveStatePayload> SetCalendarOverrideAsync(
        string? copticDateOverride,
        bool useVespersNextDay,
        string? seasonOverride = null,
        string? dayOfWeekOverride = null,
        CancellationToken ct = default)
    {
        string? validatedDate = null;
        if (!string.IsNullOrWhiteSpace(copticDateOverride))
        {
            if (!CopticDate.TryParseIso(copticDateOverride, out var parsed))
            {
                throw new ArgumentException("Invalid copticDateOverride. Expected YYYY-MM-DD (e.g. 1741-04-29).");
            }
            validatedDate = parsed.IsoKey;
        }

        string? validatedSeason = null;
        if (!string.IsNullOrWhiteSpace(seasonOverride))
        {
            var def = CopticSeasonCatalog.FindById(seasonOverride);
            if (def is null)
            {
                throw new ArgumentException($"Unknown church season '{seasonOverride}'.");
            }
            validatedSeason = def.Id;
        }

        string? validatedDow = null;
        if (!string.IsNullOrWhiteSpace(dayOfWeekOverride))
        {
            if (!Enum.TryParse<DayOfWeek>(dayOfWeekOverride.Trim(), ignoreCase: true, out var parsedDow))
            {
                throw new ArgumentException($"Invalid dayOfWeekOverride '{dayOfWeekOverride}'. Expected Sunday through Saturday.");
            }
            validatedDow = parsedDow.ToString();
        }

        await _liveStateRepo.UpdateAsync(s => s with
        {
            CopticDateOverride = validatedDate,
            UseVespersNextDay = useVespersNextDay,
            SeasonOverride = validatedSeason,
            DayOfWeekOverride = validatedDow,
            ActiveWindowJson = null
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
                var day = ResolveActiveDay(currentState);
                var ordered = await _playlistRepo.GetOrderedChunkRefsAsync(pl.Playlist.Id, ct);
                var allowedSections = ComputeInSeasonPlaylistSections(ordered, day);
                nextChunkId = ordered
                    .FirstOrDefault(c =>
                        !c.SectionIsSkipped &&
                        allowedSections.Contains(c.SectionId) &&
                        _ruleEvaluator.Evaluate(c.ChunkLiturgicalRuleJson, day).Matches &&
                        (currentState.ShowSilentPrayers || !c.IsInaudible) &&
                        (currentState.ShowInstructions || !c.IsInstructionOnly))
                    ?.Id ?? ordered.FirstOrDefault(c => !c.SectionIsSkipped)?.Id ?? ordered.FirstOrDefault()?.Id;
            }
        }

        await _liveStateRepo.UpdateAsync(s => s with
        {
            ActivePlaylistId = string.IsNullOrWhiteSpace(playlistId) ? null : playlistId,
            ActiveChunkId = nextChunkId ?? s.ActiveChunkId,
            ActiveWindowJson = null,
            Mode = nextChunkId is not null ? "Reading" : s.Mode
        }, ct);

        return await BroadcastCurrentSnapshotAsync(ct);
    }

    public sealed record FlowStep(string ChunkId, string SectionId, string SectionTitleEn);

    public async Task<IReadOnlyList<FlowStep>> BuildBookFlowStepsAsync(
        string bookId,
        LiturgicalDayInfo day,
        bool showSilentPrayers,
        bool showInstructions,
        string? includeChunkId = null,
        CancellationToken ct = default)
    {
        var steps = new List<FlowStep>();
        var toc = await _tocService.GetEvaluatedTocAsync(bookId, day, null, ct);
        if (toc is null) return steps;

        bool SubtreeContainsActive(TocSectionNode node) =>
            !string.IsNullOrEmpty(includeChunkId) &&
            (node.Chunks.Any(c => c.Id == includeChunkId) || node.Children.Any(SubtreeContainsActive));

        void Collect(IReadOnlyList<TocSectionNode> nodes, bool ancestorSkipped)
        {
            foreach (var node in nodes)
            {
                var isSkipped = ancestorSkipped || node.IsSkipped;
                var subtreeHasActive = SubtreeContainsActive(node);
                if ((!node.IsSelectedForSlot || isSkipped) && !subtreeHasActive)
                {
                    continue;
                }

                var containsActive = !string.IsNullOrEmpty(includeChunkId) && node.Chunks.Any(c => c.Id == includeChunkId);
                if ((node.IsSelectedForSlot && !isSkipped) || containsActive)
                {
                    foreach (var ch in node.Chunks)
                    {
                        var audibleAllowed = showSilentPrayers || !ch.IsInaudible;
                        var instructionAllowed = showInstructions || !ch.IsInstructionOnly;
                        var normalInclude = !isSkipped && node.IsSelectedForSlot && ch.MatchesActiveDate && audibleAllowed && instructionAllowed;
                        if (normalInclude || ch.Id == includeChunkId)
                        {
                            steps.Add(new FlowStep(ch.Id, node.Id, node.TitleEn));
                        }
                    }
                }

                Collect(node.Children, isSkipped);
            }
        }

        Collect(toc.Sections, ancestorSkipped: false);
        return steps;
    }

    public async Task<IReadOnlyList<string>> BuildBookFlowSequenceAsync(
        string bookId,
        LiturgicalDayInfo day,
        bool showSilentPrayers,
        bool showInstructions,
        string? includeChunkId = null,
        CancellationToken ct = default)
    {
        var steps = await BuildBookFlowStepsAsync(bookId, day, showSilentPrayers, showInstructions, includeChunkId, ct);
        return steps.Select(s => s.ChunkId).ToList();
    }

    public async Task<LiveStatePayload> StartBookFlowAsync(string bookId, CancellationToken ct = default)
    {
        var book = await _libraryRepo.GetBookByIdAsync(bookId, ct)
                   ?? throw new KeyNotFoundException($"Book '{bookId}' not found.");

        var currentState = await _liveStateRepo.GetAsync(ct);
        var day = ResolveActiveDay(currentState);
        var sequence = await BuildBookFlowSequenceAsync(
            book.Id,
            day,
            currentState.ShowSilentPrayers,
            currentState.ShowInstructions,
            includeChunkId: null,
            ct);

        if (sequence.Count == 0)
        {
            throw new InvalidOperationException(
                $"No prayers matched {day.CopticDate.FormattedEn} ({day.DayOfWeek} · {day.PrimarySeason}) in '{book.TitleEn}'.");
        }

        await _liveStateRepo.UpdateAsync(s => s with
        {
            ActivePlaylistId = null,
            ActiveChunkId = sequence[0],
            ActiveWindowJson = null,
            Mode = "Reading"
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
        var day = ResolveActiveDay(state);
        var pinned = await _libraryRepo.GetPinnedSectionsAsync(ct);
        var items = new List<QuickPinItem>(pinned.Count);
        foreach (var sec in pinned)
        {
            var chunks = await _libraryRepo.GetChunksBySectionAsync(sec.Id, ct);
            var first = chunks.FirstOrDefault(c =>
                            _ruleEvaluator.Evaluate(c.LiturgicalRuleJson, day).Matches &&
                            (state.ShowSilentPrayers || !c.IsInaudible) &&
                            (state.ShowInstructions || !TocService.IsInstructionOnlyBlocksJson(c.BlocksJson)))
                        ?? chunks.FirstOrDefault(c =>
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

    public LiturgicalDayInfo ResolveActiveDay(LiveStateRecord state)
    {
        LiturgicalDayInfo day;
        if (!string.IsNullOrWhiteSpace(state.CopticDateOverride) &&
            CopticDate.TryParseIso(state.CopticDateOverride, out var parsedCoptic))
        {
            day = _calendar.GetLiturgicalDayForCopticDate(parsedCoptic);
        }
        else
        {
            day = _calendar.GetLiturgicalDay(DateOnly.FromDateTime(DateTime.Now), state.UseVespersNextDay);
        }

        var withSeason = _calendar.ApplySeasonOverride(day, state.SeasonOverride);
        return _calendar.ApplyDayOfWeekOverride(withSeason, state.DayOfWeekOverride);
    }

    public async Task<(string SectionId, string ChunkId, string? Label)?> ResolveFirstChunkInSectionAsync(
        string sectionOrBookTarget,
        CancellationToken ct = default)
    {
        var state = await _liveStateRepo.GetAsync(ct);
        var day = ResolveActiveDay(state);

        // Dynamic book-level link (e.g. "book:synaxarium" -> today's matching section/chunk!)
        if (sectionOrBookTarget.StartsWith("book:", StringComparison.OrdinalIgnoreCase))
        {
            var targetBookId = sectionOrBookTarget["book:".Length..].Trim();
            var toc = await _tocService.GetEvaluatedTocAsync(targetBookId, day, null, ct);
            if (toc is null) return null;
            var firstInBook = FindFirstMatchingChunkInNodes(toc.Sections, state.ShowSilentPrayers, state.ShowInstructions);
            return firstInBook;
        }

        // Direct section lookup (including parent sections whose chunks live in child sections!)
        var sec = await _libraryRepo.GetSectionByIdAsync(sectionOrBookTarget, ct);
        if (sec is null) return null;

        var directChunks = await _libraryRepo.GetChunksBySectionAsync(sec.Id, ct);
        if (directChunks.Count > 0)
        {
            var match = directChunks.FirstOrDefault(c =>
                            _ruleEvaluator.Evaluate(c.LiturgicalRuleJson, day).Matches &&
                            (state.ShowSilentPrayers || !c.IsInaudible) &&
                            (state.ShowInstructions || !TocService.IsInstructionOnlyBlocksJson(c.BlocksJson)))
                        ?? directChunks.FirstOrDefault(c =>
                            (state.ShowSilentPrayers || !c.IsInaudible) &&
                            (state.ShowInstructions || !TocService.IsInstructionOnlyBlocksJson(c.BlocksJson)))
                        ?? directChunks.FirstOrDefault();
            if (match is not null)
            {
                return (sec.Id, match.Id, match.Label);
            }
        }

        // Parent section with no direct chunks: walk its evaluated TOC subtree
        var bookToc = await _tocService.GetEvaluatedTocAsync(sec.BookId, day, null, ct);
        if (bookToc is null) return null;

        TocSectionNode? FindNode(IReadOnlyList<TocSectionNode> nodes)
        {
            foreach (var n in nodes)
            {
                if (string.Equals(n.Id, sec.Id, StringComparison.Ordinal)) return n;
                var found = FindNode(n.Children);
                if (found is not null) return found;
            }
            return null;
        }

        var targetNode = FindNode(bookToc.Sections);
        if (targetNode is null) return null;

        return FindFirstMatchingChunkInNodes([targetNode], state.ShowSilentPrayers, state.ShowInstructions)
               ?? FindFirstAnyChunkInNodes([targetNode]);
    }

    private static (string SectionId, string ChunkId, string? Label)? FindFirstMatchingChunkInNodes(
        IReadOnlyList<TocSectionNode> nodes,
        bool showSilentPrayers,
        bool showInstructions)
    {
        foreach (var node in nodes)
        {
            if (!node.IsSelectedForSlot || node.IsSkipped) continue;
            var match = node.Chunks.FirstOrDefault(c =>
                c.MatchesActiveDate &&
                (showSilentPrayers || !c.IsInaudible) &&
                (showInstructions || !c.IsInstructionOnly));
            if (match is not null)
            {
                return (node.Id, match.Id, match.Label);
            }
            var childMatch = FindFirstMatchingChunkInNodes(node.Children, showSilentPrayers, showInstructions);
            if (childMatch is not null) return childMatch;
        }
        return null;
    }

    private static (string SectionId, string ChunkId, string? Label)? FindFirstAnyChunkInNodes(
        IReadOnlyList<TocSectionNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Chunks.Count > 0)
            {
                return (node.Id, node.Chunks[0].Id, node.Chunks[0].Label);
            }
            var child = FindFirstAnyChunkInNodes(node.Children);
            if (child is not null) return child;
        }
        return null;
    }

    private async Task<List<CrossRefLinkInfo>> ResolveCrossRefsAsync(
        ResolvedChunkPayload chunk,
        LiturgicalDayInfo day,
        CancellationToken ct)
    {
        var refIds = new List<string>();
        void AddUnique(string? id)
        {
            if (!string.IsNullOrWhiteSpace(id) && !refIds.Contains(id, StringComparer.Ordinal))
            {
                refIds.Add(id);
            }
        }

        AddUnique(chunk.CrossRefSectionId);
        foreach (var blk in chunk.Blocks)
        {
            AddUnique(blk.CrossRefSectionId);
        }

        if (refIds.Count == 0) return [];

        var results = new List<CrossRefLinkInfo>(refIds.Count);
        foreach (var refId in refIds)
        {
            if (refId.StartsWith("book:", StringComparison.OrdinalIgnoreCase))
            {
                var targetBookId = refId["book:".Length..].Trim();
                var targetBook = await _libraryRepo.GetBookByIdAsync(targetBookId, ct);
                if (targetBook is null) continue;

                // Try to show today's active section title (e.g. "4 Kiahk — ...")
                var readings = await _tocService.GetTodayReadingsAsync(day, ct);
                var todayForBook = readings.FirstOrDefault(r => string.Equals(r.Book.Id, targetBookId, StringComparison.OrdinalIgnoreCase));
                results.Add(new CrossRefLinkInfo(
                    SectionId: refId,
                    BookId: targetBook.Id,
                    BookTitleEn: targetBook.TitleEn,
                    SectionTitleEn: todayForBook?.Section.TitleEn ?? $"Today ({day.CopticDate.FormattedEn})",
                    SectionTitleAr: todayForBook?.Section.TitleAr));
                continue;
            }

            var sec = await _libraryRepo.GetSectionByIdAsync(refId, ct);
            if (sec is null) continue;
            var book = await _libraryRepo.GetBookByIdAsync(sec.BookId, ct);
            results.Add(new CrossRefLinkInfo(
                SectionId: sec.Id,
                BookId: sec.BookId,
                BookTitleEn: book?.TitleEn ?? sec.BookId,
                SectionTitleEn: sec.TitleEn,
                SectionTitleAr: sec.TitleAr));
        }
        return results;
    }

    private async Task HandleControlTransferredAsync(ControlTransferEvent ev)
    {
        await _hubContext.Clients.Group(ReaderHub.AdminsGroup).SendAsync(ControlTransferredEvent, ev);
        await BroadcastCurrentSnapshotAsync();
    }

    private HashSet<string> ComputeInSeasonPlaylistSections(
        IReadOnlyList<PlaylistChunkRef> playlistChunks,
        LiturgicalDayInfo day)
    {
        var distinctSections = playlistChunks
            .GroupBy(c => c.SectionId, StringComparer.Ordinal)
            .Select(g =>
            {
                var first = g.First();
                var eval = _ruleEvaluator.Evaluate(first.SectionLiturgicalRuleJson, day);
                return (
                    SectionId: first.SectionId,
                    SlotKey: first.SectionSlotKey,
                    RuleJson: first.SectionLiturgicalRuleJson,
                    Eval: eval);
            })
            .ToList();

        var allowed = new HashSet<string>(StringComparer.Ordinal);

        // 1. Non-slot sections: include iff rule matches active liturgical day/season
        foreach (var s in distinctSections.Where(x => string.IsNullOrWhiteSpace(x.SlotKey)))
        {
            if (s.Eval.Matches)
            {
                allowed.Add(s.SectionId);
            }
        }

        // 2. Slot-keyed sections: pick highest-priority matching variant(s), falling back only to rule-less default
        foreach (var slotGroup in distinctSections
                     .Where(x => !string.IsNullOrWhiteSpace(x.SlotKey))
                     .GroupBy(x => x.SlotKey!, StringComparer.Ordinal))
        {
            var matching = slotGroup.Where(x => x.Eval.Matches).ToList();
            if (matching.Count > 0)
            {
                var maxPriority = matching.Max(x => x.Eval.Priority);
                foreach (var winner in matching.Where(x => x.Eval.Priority == maxPriority))
                {
                    allowed.Add(winner.SectionId);
                }
            }
            else
            {
                var fallback = slotGroup
                    .Where(x => string.IsNullOrWhiteSpace(x.RuleJson))
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(fallback.SectionId))
                {
                    allowed.Add(fallback.SectionId);
                }
            }
        }

        return allowed;
    }

    private async Task<(
        string? PrevId,
        string? NextId,
        string? PrevSectionFirstChunkId,
        string? NextSectionFirstChunkId,
        string? NextSectionTitleEn,
        int? Position,
        int? Total)> ComputeAdjacentChunksAsync(
        string bookId,
        string activeChunkId,
        string? activePlaylistId,
        LiturgicalDayInfo day,
        bool showSilentPrayers,
        bool showInstructions,
        CancellationToken ct)
    {
        IReadOnlyList<FlowStep> steps;

        if (!string.IsNullOrWhiteSpace(activePlaylistId))
        {
            var seqList = new List<FlowStep>();
            var playlistChunks = await _playlistRepo.GetOrderedChunkRefsAsync(activePlaylistId, ct);
            var allowedSections = ComputeInSeasonPlaylistSections(playlistChunks, day);
            foreach (var ch in playlistChunks)
            {
                var sectionInSeason = allowedSections.Contains(ch.SectionId);
                var chunkInSeason = _ruleEvaluator.Evaluate(ch.ChunkLiturgicalRuleJson, day).Matches;
                var allowed = !ch.SectionIsSkipped &&
                              sectionInSeason &&
                              chunkInSeason &&
                              (showSilentPrayers || !ch.IsInaudible) &&
                              (showInstructions || !ch.IsInstructionOnly);
                if (allowed || ch.Id == activeChunkId)
                {
                    seqList.Add(new FlowStep(ch.Id, ch.SectionId, ch.SectionTitleEn));
                }
            }
            steps = seqList;
        }
        else
        {
            steps = await BuildBookFlowStepsAsync(
                bookId,
                day,
                showSilentPrayers,
                showInstructions,
                includeChunkId: activeChunkId,
                ct);
        }

        var idx = -1;
        for (var i = 0; i < steps.Count; i++)
        {
            if (string.Equals(steps[i].ChunkId, activeChunkId, StringComparison.Ordinal))
            {
                idx = i;
                break;
            }
        }

        if (idx < 0)
        {
            return (null, null, null, null, null, null, null);
        }

        var prevId = idx > 0 ? steps[idx - 1].ChunkId : null;
        var nextId = idx + 1 < steps.Count ? steps[idx + 1].ChunkId : null;

        var currentSectionId = steps[idx].SectionId;

        string? nextSecFirstId = null;
        string? nextSecTitle = null;
        for (var j = idx + 1; j < steps.Count; j++)
        {
            if (!string.Equals(steps[j].SectionId, currentSectionId, StringComparison.Ordinal))
            {
                nextSecFirstId = steps[j].ChunkId;
                nextSecTitle = steps[j].SectionTitleEn;
                break;
            }
        }

        string? prevSecFirstId = null;
        for (var j = idx - 1; j >= 0; j--)
        {
            if (!string.Equals(steps[j].SectionId, currentSectionId, StringComparison.Ordinal))
            {
                var targetSecId = steps[j].SectionId;
                while (j > 0 && string.Equals(steps[j - 1].SectionId, targetSecId, StringComparison.Ordinal))
                {
                    j--;
                }
                prevSecFirstId = steps[j].ChunkId;
                break;
            }
        }

        return (prevId, nextId, prevSecFirstId, nextSecFirstId, nextSecTitle, idx + 1, steps.Count);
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

    private sealed record ResolvedSectionStream(
        SectionRecord Section,
        IReadOnlyList<string> Columns,
        IReadOnlyList<SectionBlockStreamItem> Items,
        Dictionary<string, IReadOnlyList<ResolvedTokenInfo>> TokensByChunk);

    private static ActiveWindowState? TryParseActiveWindow(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<ActiveWindowState>(json);
        }
        catch
        {
            return null;
        }
    }

    private async Task<ResolvedSectionStream?> ResolveSectionStreamCoreAsync(
        string sectionId,
        LiveStateRecord state,
        LiturgicalDayInfo day,
        IReadOnlyDictionary<string, string> overrides,
        CancellationToken ct)
    {
        var sec = await _libraryRepo.GetSectionByIdAsync(sectionId, ct);
        if (sec is null) return null;

        var chunks = await _libraryRepo.GetChunksBySectionAsync(sectionId, ct);
        var activeChunks = chunks
            .Where(c =>
                _ruleEvaluator.Evaluate(c.LiturgicalRuleJson, day).Matches &&
                (state.ShowSilentPrayers || !c.IsInaudible) &&
                (state.ShowInstructions || !TocService.IsInstructionOnlyBlocksJson(c.BlocksJson)))
            .ToList();

        var items = new List<SectionBlockStreamItem>();
        var colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tokensByChunk = new Dictionary<string, IReadOnlyList<ResolvedTokenInfo>>(StringComparer.Ordinal);

        foreach (var ch in activeChunks)
        {
            var resolved = await _variableResolver.ResolveChunkAsync(ch, day, overrides, null, ct);
            tokensByChunk[ch.Id] = resolved.ResolvedTokens;

            foreach (var col in resolved.Columns)
            {
                if (!string.IsNullOrWhiteSpace(col))
                {
                    colSet.Add(col.ToLowerInvariant());
                }
            }

            var chunkCrossRef = ch.CrossRefSectionId;
            if (string.IsNullOrWhiteSpace(chunkCrossRef))
            {
                chunkCrossRef = resolved.Blocks
                    .Select(b => b.CrossRefSectionId)
                    .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            }

            var addedForChunk = 0;
            foreach (var blk in resolved.Blocks)
            {
                var isRubric = string.Equals(blk.Type, "rubric", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(blk.Type, "cross_ref", StringComparison.OrdinalIgnoreCase);
                if (!state.ShowInstructions && isRubric)
                {
                    continue;
                }

                var isBlockInaudible = blk.IsInaudible || ch.IsInaudible;
                if (!state.ShowSilentPrayers && isBlockInaudible)
                {
                    continue;
                }

                var effectiveSpeaker = !string.IsNullOrWhiteSpace(blk.Speaker) &&
                                       !string.Equals(blk.Speaker, "None", StringComparison.OrdinalIgnoreCase)
                    ? blk.Speaker
                    : (!string.Equals(ch.SpeakerRole, "None", StringComparison.OrdinalIgnoreCase)
                        ? ch.SpeakerRole
                        : null);

                var normalizedBlock = blk with
                {
                    Speaker = effectiveSpeaker,
                    IsInaudible = isBlockInaudible,
                    CrossRefSectionId = !string.IsNullOrWhiteSpace(blk.CrossRefSectionId)
                        ? blk.CrossRefSectionId
                        : (addedForChunk == 0 ? chunkCrossRef : null)
                };

                items.Add(new SectionBlockStreamItem(
                    Index: items.Count,
                    SourceChunkId: ch.Id,
                    Block: normalizedBlock,
                    IsInaudible: isBlockInaudible,
                    IsSeasonal: ch.IsSeasonal));
                addedForChunk++;
            }
        }

        var canonicalCols = new[] { "en", "cop", "ar" }.Where(c => colSet.Contains(c)).ToList();
        if (canonicalCols.Count == 0) canonicalCols.Add("en");

        return new ResolvedSectionStream(sec, canonicalCols, items, tokensByChunk);
    }

    private async Task<(
        string? PrevSectionId,
        string? NextSectionId,
        string? PrevSectionFirstChunkId,
        string? NextSectionFirstChunkId,
        string? NextSectionTitleEn)> ComputeAdjacentSectionsAsync(
        string bookId,
        string sectionId,
        string? activePlaylistId,
        LiturgicalDayInfo day,
        bool showSilentPrayers,
        bool showInstructions,
        CancellationToken ct)
    {
        IReadOnlyList<FlowStep> steps;
        if (!string.IsNullOrWhiteSpace(activePlaylistId))
        {
            var seqList = new List<FlowStep>();
            var playlistChunks = await _playlistRepo.GetOrderedChunkRefsAsync(activePlaylistId, ct);
            var allowedSections = ComputeInSeasonPlaylistSections(playlistChunks, day);
            foreach (var ch in playlistChunks)
            {
                var allowed = !ch.SectionIsSkipped &&
                              allowedSections.Contains(ch.SectionId) &&
                              _ruleEvaluator.Evaluate(ch.ChunkLiturgicalRuleJson, day).Matches &&
                              (showSilentPrayers || !ch.IsInaudible) &&
                              (showInstructions || !ch.IsInstructionOnly);
                if (allowed || string.Equals(ch.SectionId, sectionId, StringComparison.Ordinal))
                {
                    seqList.Add(new FlowStep(ch.Id, ch.SectionId, ch.SectionTitleEn));
                }
            }
            steps = seqList;
        }
        else
        {
            var sectionChunks = await _libraryRepo.GetChunksBySectionAsync(sectionId, ct);
            var anchorId = sectionChunks.FirstOrDefault()?.Id;
            steps = await BuildBookFlowStepsAsync(bookId, day, showSilentPrayers, showInstructions, anchorId, ct);
        }

        // Collapse consecutive chunks into ordered distinct sections
        var orderedSections = new List<(string SectionId, string FirstChunkId, string TitleEn)>();
        foreach (var step in steps)
        {
            if (orderedSections.Count == 0 || !string.Equals(orderedSections[^1].SectionId, step.SectionId, StringComparison.Ordinal))
            {
                orderedSections.Add((step.SectionId, step.ChunkId, step.SectionTitleEn));
            }
        }

        var secIdx = orderedSections.FindIndex(x => string.Equals(x.SectionId, sectionId, StringComparison.Ordinal));
        if (secIdx < 0)
        {
            return (null, null, null, null, null);
        }

        var prev = secIdx > 0 ? orderedSections[secIdx - 1] : default;
        var next = secIdx + 1 < orderedSections.Count ? orderedSections[secIdx + 1] : default;

        return (
            PrevSectionId: secIdx > 0 ? prev.SectionId : null,
            NextSectionId: secIdx + 1 < orderedSections.Count ? next.SectionId : null,
            PrevSectionFirstChunkId: secIdx > 0 ? prev.FirstChunkId : null,
            NextSectionFirstChunkId: secIdx + 1 < orderedSections.Count ? next.FirstChunkId : null,
            NextSectionTitleEn: secIdx + 1 < orderedSections.Count ? next.TitleEn : null);
    }
}
