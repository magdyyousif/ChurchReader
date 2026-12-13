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
                crossRefs = await ResolveCrossRefsAsync(resolvedChunk, day, ct);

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
            ShowInstructions: state.ShowInstructions,
            SeasonOverride: state.SeasonOverride,
            DayOfWeekOverride: state.DayOfWeekOverride,
            CrossRefs: crossRefs,
            FlowPosition: flowPosition,
            FlowTotal: flowTotal,
            PrevSectionFirstChunkId: prevSectionFirstChunkId,
            NextSectionFirstChunkId: nextSectionFirstChunkId,
            NextSectionTitleEn: nextSectionTitleEn);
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
            DayOfWeekOverride = validatedDow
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
}
