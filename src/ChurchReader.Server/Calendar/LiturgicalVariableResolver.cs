using System.Text.Json;
using System.Text.RegularExpressions;
using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Calendar;

public sealed record ResolvedTokenInfo(
    string Key,
    string Source,
    string? SelectedOptionId,
    string? ValueEn,
    string? ValueCop,
    string? ValueAr,
    IReadOnlyList<LiturgicalVariableOptionRecord> AvailableOptions);

public sealed record ResolvedChunkPayload(
    string Id,
    string SectionId,
    int CanonicalOrder,
    string? Label,
    string SpeakerRole,
    bool IsInaudible,
    bool IsSeasonal,
    string? CrossRefSectionId,
    IReadOnlyList<string> Columns,
    IReadOnlyList<ChunkBlock> Blocks,
    IReadOnlyList<ResolvedTokenInfo> ResolvedTokens);

public sealed partial class LiturgicalVariableResolver(
    LiturgicalVariableRepository variableRepository,
    LiturgicalRuleEvaluator ruleEvaluator)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [GeneratedRegex(@"\{\{([A-Za-z0-9_]+)\}\}", RegexOptions.Compiled)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"\s+([.,;:!?\u060C\u061B])", RegexOptions.Compiled)]
    private static partial Regex SpaceBeforePunctuationRegex();

    public async Task<IReadOnlyDictionary<string, ResolvedTokenInfo>> ResolveAllVariablesAsync(
        LiturgicalDayInfo day,
        IReadOnlyDictionary<string, string>? liveOverrides = null,
        string? serviceType = null,
        CancellationToken ct = default)
    {
        var variables = await variableRepository.GetAllVariablesAsync(ct);
        var profile = await variableRepository.GetChurchProfileAsync(ct);

        var resolved = new Dictionary<string, ResolvedTokenInfo>(StringComparer.Ordinal);

        // 1. Church Profile entries (PopeName, BishopName, ChurchTitle, etc.)
        foreach (var entry in profile)
        {
            resolved[entry.Key] = new ResolvedTokenInfo(
                Key: entry.Key,
                Source: "Profile",
                SelectedOptionId: null,
                ValueEn: entry.ValueEn ?? string.Empty,
                ValueCop: entry.ValueCop ?? string.Empty,
                ValueAr: entry.ValueAr ?? string.Empty,
                AvailableOptions: []);
        }

        // 2. Seasonal / rule-driven liturgical variables
        foreach (var v in variables)
        {
            LiturgicalVariableOptionRecord? selected = null;
            var source = "Seasonal";

            // Check live admin override by OptionId first
            if (liveOverrides is not null &&
                liveOverrides.TryGetValue(v.Variable.Key, out var overrideOptionId) &&
                !string.IsNullOrWhiteSpace(overrideOptionId))
            {
                selected = v.Options.FirstOrDefault(o =>
                    string.Equals(o.Id, overrideOptionId, StringComparison.OrdinalIgnoreCase));
                if (selected is not null)
                {
                    source = "Override";
                }
            }

            if (selected is null)
            {
                // Evaluate options in Priority DESC order, preferring rule-matching options over default (null rule)
                var ruleOptions = v.Options
                    .Where(o => !string.IsNullOrWhiteSpace(o.LiturgicalRuleJson))
                    .OrderByDescending(o => o.Priority)
                    .ThenBy(o => o.Id, StringComparer.Ordinal);

                foreach (var opt in ruleOptions)
                {
                    if (ruleEvaluator.Evaluate(opt.LiturgicalRuleJson, day, serviceType).Matches)
                    {
                        selected = opt;
                        break;
                    }
                }

                // Fall back to default option (null rule)
                selected ??= v.Options
                    .Where(o => string.IsNullOrWhiteSpace(o.LiturgicalRuleJson))
                    .OrderByDescending(o => o.Priority)
                    .FirstOrDefault();
            }

            resolved[v.Variable.Key] = new ResolvedTokenInfo(
                Key: v.Variable.Key,
                Source: source,
                SelectedOptionId: selected?.Id,
                ValueEn: selected?.ValueEn ?? string.Empty,
                ValueCop: selected?.ValueCop ?? string.Empty,
                ValueAr: selected?.ValueAr ?? string.Empty,
                AvailableOptions: v.Options);
        }

        return resolved;
    }

    public async Task<ResolvedChunkPayload> ResolveChunkAsync(
        ChunkRecord chunk,
        LiturgicalDayInfo day,
        IReadOnlyDictionary<string, string>? liveOverrides = null,
        string? serviceType = null,
        CancellationToken ct = default)
    {
        var columns = DeserializeList<string>(chunk.ColumnsJson);
        var rawBlocks = DeserializeList<ChunkBlock>(chunk.BlocksJson);

        var allResolved = await ResolveAllVariablesAsync(day, liveOverrides, serviceType, ct);
        var usedKeys = new HashSet<string>(StringComparer.Ordinal);
        var usedTokens = new List<ResolvedTokenInfo>();

        string? ReplaceTokens(string? text, Func<ResolvedTokenInfo, string?> valueSelector)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            var replaced = TokenRegex().Replace(text, match =>
            {
                var key = match.Groups[1].Value;
                if (allResolved.TryGetValue(key, out var info))
                {
                    if (usedKeys.Add(key))
                    {
                        usedTokens.Add(info);
                    }
                    return valueSelector(info) ?? string.Empty;
                }

                if (usedKeys.Add(key))
                {
                    usedTokens.Add(new ResolvedTokenInfo(key, "Unresolved", null, "", "", "", []));
                }
                return string.Empty;
            });

            return CleanupWhitespace(replaced);
        }

        var resolvedBlocks = rawBlocks
            .Select(b => b with
            {
                En = ReplaceTokens(b.En, t => t.ValueEn),
                Cop = ReplaceTokens(b.Cop, t => t.ValueCop),
                Ar = ReplaceTokens(b.Ar, t => t.ValueAr),
                El = ReplaceTokens(b.El, t => t.ValueEn)
            })
            .ToList();

        return new ResolvedChunkPayload(
            Id: chunk.Id,
            SectionId: chunk.SectionId,
            CanonicalOrder: chunk.CanonicalOrder,
            Label: chunk.Label,
            SpeakerRole: chunk.SpeakerRole,
            IsInaudible: chunk.IsInaudible,
            IsSeasonal: chunk.IsSeasonal,
            CrossRefSectionId: chunk.CrossRefSectionId,
            Columns: columns,
            Blocks: resolvedBlocks,
            ResolvedTokens: usedTokens);
    }

    public static IReadOnlyDictionary<string, string>? ParseOverridesJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string CleanupWhitespace(string text)
    {
        var collapsed = MultiSpaceRegex().Replace(text, " ");
        collapsed = SpaceBeforePunctuationRegex().Replace(collapsed, "$1");
        return collapsed.Trim();
    }

    private static IReadOnlyList<T> DeserializeList<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
    }
}
