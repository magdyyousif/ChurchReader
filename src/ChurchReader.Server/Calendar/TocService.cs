using System.Text.Json;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Calendar;

public sealed record TocChunkSummary(
    string Id,
    int CanonicalOrder,
    string? Label,
    string SpeakerRole,
    bool IsInaudible,
    bool IsSeasonal,
    bool MatchesActiveDate,
    bool IsInstructionOnly = false,
    string? LiturgicalRuleJson = null);

public sealed record TocSectionNode(
    string Id,
    string? ParentSectionId,
    string TitleEn,
    string? TitleAr,
    string? TitleCop,
    int CanonicalOrder,
    string? SlotKey,
    bool IsPinnedQuickJump,
    string? SourcePageRange,
    bool MatchesActiveDate,
    bool IsSelectedForSlot,
    int RulePriority,
    IReadOnlyList<TocChunkSummary> Chunks,
    IReadOnlyList<TocSectionNode> Children,
    string? LiturgicalRuleJson = null,
    bool IsSkipped = false,
    bool HasCommentary = false);

public sealed record EvaluatedBookToc(
    BookRecord Book,
    LiturgicalDayInfo LiturgicalDay,
    IReadOnlyList<TocSectionNode> Sections);

public sealed record DailyReadingItem(
    BookRecord Book,
    SectionRecord Section,
    IReadOnlyList<TocChunkSummary> Chunks);

public sealed class TocService(
    LibraryRepository libraryRepository,
    LiturgicalRuleEvaluator ruleEvaluator)
{
    public static bool IsInstructionOnlyBlocksJson(string? blocksJson)
    {
        if (string.IsNullOrWhiteSpace(blocksJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(blocksJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return false;
            }
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (!elem.TryGetProperty("type", out var typeProp))
                {
                    return false;
                }
                var t = typeProp.GetString();
                if (!string.Equals(t, "rubric", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(t, "cross_ref", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<EvaluatedBookToc?> GetEvaluatedTocAsync(
        string bookId,
        LiturgicalDayInfo day,
        string? serviceType = null,
        CancellationToken ct = default)
    {
        var book = await libraryRepository.GetBookByIdAsync(bookId, ct);
        if (book is null)
        {
            return null;
        }

        var sections = await libraryRepository.GetSectionsByBookAsync(bookId, ct);
        var chunks = await libraryRepository.GetOrderedChunksForBookAsync(bookId, ct);
        var chunksBySection = chunks
            .GroupBy(c => c.SectionId)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.CanonicalOrder).ThenBy(c => c.Id, StringComparer.Ordinal).ToList());

        var childrenByParent = sections
            .GroupBy(s => s.ParentSectionId ?? string.Empty)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(s => s.CanonicalOrder).ThenBy(s => s.Id, StringComparer.Ordinal).ToList());

        List<TocSectionNode> BuildLevel(string parentKey)
        {
            if (!childrenByParent.TryGetValue(parentKey, out var siblings))
            {
                return [];
            }

            // Evaluate each sibling rule
            var evaluated = siblings
                .Select(sec => (Section: sec, Eval: ruleEvaluator.Evaluate(sec.LiturgicalRuleJson, day, serviceType)))
                .ToList();

            // Determine winning variant(s) per SlotKey among siblings
            var selectedIdsBySlot = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slotGroup in evaluated.Where(x => !string.IsNullOrWhiteSpace(x.Section.SlotKey)).GroupBy(x => x.Section.SlotKey!))
            {
                var matching = slotGroup.Where(x => x.Eval.Matches).ToList();
                if (matching.Count > 0)
                {
                    var maxPriority = matching.Max(x => x.Eval.Priority);
                    foreach (var winner in matching.Where(x => x.Eval.Priority == maxPriority))
                    {
                        selectedIdsBySlot.Add(winner.Section.Id);
                    }
                }
                else
                {
                    // Fall back ONLY if the slot contains an explicit default (rule-less) variant.
                    // Optional seasonal-only slots (e.g. seasonal doxologies) stay unselected on non-matching days.
                    var defaultFallback = slotGroup
                        .Where(x => string.IsNullOrWhiteSpace(x.Section.LiturgicalRuleJson))
                        .OrderBy(x => x.Eval.Priority)
                        .ThenBy(x => x.Section.CanonicalOrder)
                        .FirstOrDefault();
                    if (defaultFallback.Section is not null)
                    {
                        selectedIdsBySlot.Add(defaultFallback.Section.Id);
                    }
                }
            }

            var nodes = new List<TocSectionNode>(evaluated.Count);
            foreach (var (sec, eval) in evaluated)
            {
                var isSelected = string.IsNullOrWhiteSpace(sec.SlotKey)
                    ? eval.Matches
                    : selectedIdsBySlot.Contains(sec.Id);

                var secChunks = chunksBySection.GetValueOrDefault(sec.Id, [])
                    .Select(c => new TocChunkSummary(
                        Id: c.Id,
                        CanonicalOrder: c.CanonicalOrder,
                        Label: c.Label,
                        SpeakerRole: c.SpeakerRole,
                        IsInaudible: c.IsInaudible,
                        IsSeasonal: c.IsSeasonal,
                        MatchesActiveDate: ruleEvaluator.Evaluate(c.LiturgicalRuleJson, day, serviceType).Matches,
                        IsInstructionOnly: IsInstructionOnlyBlocksJson(c.BlocksJson),
                        LiturgicalRuleJson: c.LiturgicalRuleJson))
                    .ToList();

                nodes.Add(new TocSectionNode(
                    Id: sec.Id,
                    ParentSectionId: sec.ParentSectionId,
                    TitleEn: sec.TitleEn,
                    TitleAr: sec.TitleAr,
                    TitleCop: sec.TitleCop,
                    CanonicalOrder: sec.CanonicalOrder,
                    SlotKey: sec.SlotKey,
                    IsPinnedQuickJump: sec.IsPinnedQuickJump,
                    SourcePageRange: sec.SourcePageRange,
                    MatchesActiveDate: eval.Matches,
                    IsSelectedForSlot: isSelected,
                    RulePriority: eval.Priority,
                    Chunks: secChunks,
                    Children: BuildLevel(sec.Id),
                    LiturgicalRuleJson: sec.LiturgicalRuleJson,
                    IsSkipped: sec.IsSkipped,
                    HasCommentary: !string.IsNullOrWhiteSpace(sec.CommentaryEn) || !string.IsNullOrWhiteSpace(sec.CommentaryAr)));
            }

            return nodes;
        }

        return new EvaluatedBookToc(book, day, BuildLevel(string.Empty));
    }

    public async Task<IReadOnlyList<DailyReadingItem>> GetTodayReadingsAsync(
        LiturgicalDayInfo day,
        CancellationToken ct = default)
    {
        var books = await libraryRepository.GetBooksAsync(ct);
        var readingBooks = books
            .Where(b => string.Equals(b.BookType, "DailyReadings", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var results = new List<DailyReadingItem>();
        foreach (var book in readingBooks)
        {
            var sections = await libraryRepository.GetSectionsByBookAsync(book.Id, ct);
            var byId = sections.ToDictionary(s => s.Id, StringComparer.Ordinal);
            bool IsEffectivelySkipped(SectionRecord s)
            {
                var cur = s;
                var guard = 0;
                while (cur is not null && guard++ < 16)
                {
                    if (cur.IsSkipped) return true;
                    if (string.IsNullOrEmpty(cur.ParentSectionId) || !byId.TryGetValue(cur.ParentSectionId, out cur))
                    {
                        break;
                    }
                }
                return false;
            }

            var matchedSections = sections
                .Where(s => !IsEffectivelySkipped(s) && !string.IsNullOrWhiteSpace(s.LiturgicalRuleJson))
                .Select(s => (Section: s, Eval: ruleEvaluator.Evaluate(s.LiturgicalRuleJson, day)))
                .Where(x => x.Eval.Matches)
                .OrderByDescending(x => x.Eval.Priority)
                .ThenBy(x => x.Section.CanonicalOrder)
                .ToList();

            foreach (var (sec, _) in matchedSections)
            {
                var chunks = await libraryRepository.GetChunksBySectionAsync(sec.Id, ct);
                var summaries = chunks
                    .Select(c => new TocChunkSummary(
                        c.Id, c.CanonicalOrder, c.Label, c.SpeakerRole, c.IsInaudible, c.IsSeasonal, true))
                    .ToList();

                results.Add(new DailyReadingItem(book, sec, summaries));
            }
        }

        return results;
    }
}
