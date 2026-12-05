using System.Text.Json;

namespace ChurchReader.Server.Calendar;

public sealed class LiturgicalRuleEvaluator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public RuleEvaluationResult Evaluate(string? ruleJson, LiturgicalDayInfo day, string? serviceType = null)
    {
        if (string.IsNullOrWhiteSpace(ruleJson))
        {
            return new RuleEvaluationResult(true, 0);
        }

        LiturgicalRuleSet? ruleSet;
        try
        {
            ruleSet = JsonSerializer.Deserialize<LiturgicalRuleSet>(ruleJson, JsonOptions);
        }
        catch (JsonException)
        {
            return new RuleEvaluationResult(false, 0);
        }

        if (ruleSet is null)
        {
            return new RuleEvaluationResult(true, 0);
        }

        var conditions = ExtractConditions(ruleSet);
        if (conditions.Count == 0)
        {
            return new RuleEvaluationResult(true, ruleSet.Priority);
        }

        var requireAll = string.Equals(ruleSet.MatchMode, "all", StringComparison.OrdinalIgnoreCase);
        var matched = requireAll
            ? conditions.All(c => EvaluateCondition(c, day, serviceType))
            : conditions.Any(c => EvaluateCondition(c, day, serviceType));

        return new RuleEvaluationResult(matched, ruleSet.Priority);
    }

    private static List<LiturgicalCondition> ExtractConditions(LiturgicalRuleSet ruleSet)
    {
        var list = new List<LiturgicalCondition>();
        if (ruleSet.Rules is { Count: > 0 })
        {
            list.AddRange(ruleSet.Rules);
        }

        var rootShorthand = new LiturgicalCondition
        {
            CopticDate = ruleSet.CopticDate,
            CopticRange = ruleSet.CopticRange,
            CopticDayOfMonth = ruleSet.CopticDayOfMonth,
            ExcludeMonths = ruleSet.ExcludeMonths,
            PaschaOffset = ruleSet.PaschaOffset,
            PaschaOffsetRange = ruleSet.PaschaOffsetRange,
            Seasons = ruleSet.Seasons,
            AgriculturalPeriods = ruleSet.AgriculturalPeriods,
            DaysOfWeek = ruleSet.DaysOfWeek,
            Tune = ruleSet.Tune,
            ServiceTypes = ruleSet.ServiceTypes
        };

        if (rootShorthand.HasAnyConstraint)
        {
            list.Add(rootShorthand);
        }

        return list;
    }

    private static bool EvaluateCondition(LiturgicalCondition cond, LiturgicalDayInfo day, string? serviceType)
    {
        if (!cond.HasAnyConstraint)
        {
            return true;
        }

        // All populated fields within a single condition must match (AND within condition)
        if (!string.IsNullOrWhiteSpace(cond.CopticDate))
        {
            if (!TryParseMmDd(cond.CopticDate, out var m, out var d) ||
                day.CopticDate.Month != m || day.CopticDate.Day != d)
            {
                return false;
            }
        }

        if (cond.CopticRange is not null)
        {
            if (!TryParseMmDd(cond.CopticRange.From, out var fm, out var fd) ||
                !TryParseMmDd(cond.CopticRange.To, out var tm, out var td) ||
                !CopticCalendarService.IsInCopticRange(day.CopticDate.Month, day.CopticDate.Day, fm, fd, tm, td))
            {
                return false;
            }
        }

        if (cond.CopticDayOfMonth is int targetDay)
        {
            if (day.CopticDate.Day != targetDay)
            {
                return false;
            }
            if (cond.ExcludeMonths is { Count: > 0 } && cond.ExcludeMonths.Contains(day.CopticDate.Month))
            {
                return false;
            }
        }

        if (cond.PaschaOffset is int targetOffset && day.PaschaOffset != targetOffset)
        {
            return false;
        }

        if (cond.PaschaOffsetRange is not null)
        {
            if (day.PaschaOffset < cond.PaschaOffsetRange.Min || day.PaschaOffset > cond.PaschaOffsetRange.Max)
            {
                return false;
            }
        }

        if (cond.Seasons is { Count: > 0 })
        {
            var matchesSeason = cond.Seasons.Any(s =>
                day.ActiveSeasons.Contains(s, StringComparer.OrdinalIgnoreCase));
            if (!matchesSeason)
            {
                return false;
            }
        }

        if (cond.AgriculturalPeriods is { Count: > 0 })
        {
            if (!cond.AgriculturalPeriods.Contains(day.AgriculturalPeriod, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (cond.DaysOfWeek is { Count: > 0 })
        {
            var dowName = day.DayOfWeek.ToString();
            if (!cond.DaysOfWeek.Contains(dowName, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(cond.Tune))
        {
            if (!string.Equals(day.Tune, cond.Tune, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (cond.ServiceTypes is { Count: > 0 } && !string.IsNullOrWhiteSpace(serviceType))
        {
            if (!cond.ServiceTypes.Contains(serviceType, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseMmDd(string value, out int month, out int day)
    {
        month = 0;
        day = 0;
        var parts = value.Trim().Split('-');
        if (parts.Length != 2) return false;
        return int.TryParse(parts[0], out month) &&
               int.TryParse(parts[1], out day) &&
               month is >= 1 and <= 13 &&
               day is >= 1 and <= 30;
    }
}
