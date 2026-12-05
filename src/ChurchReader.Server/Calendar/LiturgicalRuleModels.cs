namespace ChurchReader.Server.Calendar;

public sealed record CopticDateRangeRule(string From, string To);

public sealed record PaschaOffsetRangeRule(int Min, int Max);

public sealed record LiturgicalCondition
{
    public string? CopticDate { get; init; }
    public CopticDateRangeRule? CopticRange { get; init; }
    public int? CopticDayOfMonth { get; init; }
    public IReadOnlyList<int>? ExcludeMonths { get; init; }
    public int? PaschaOffset { get; init; }
    public PaschaOffsetRangeRule? PaschaOffsetRange { get; init; }
    public IReadOnlyList<string>? Seasons { get; init; }
    public IReadOnlyList<string>? AgriculturalPeriods { get; init; }
    public IReadOnlyList<string>? DaysOfWeek { get; init; }
    public string? Tune { get; init; }
    public IReadOnlyList<string>? ServiceTypes { get; init; }

    public bool HasAnyConstraint =>
        CopticDate is not null ||
        CopticRange is not null ||
        CopticDayOfMonth is not null ||
        PaschaOffset is not null ||
        PaschaOffsetRange is not null ||
        (Seasons is { Count: > 0 }) ||
        (AgriculturalPeriods is { Count: > 0 }) ||
        (DaysOfWeek is { Count: > 0 }) ||
        !string.IsNullOrWhiteSpace(Tune) ||
        (ServiceTypes is { Count: > 0 });
}

public sealed record LiturgicalRuleSet
{
    public string MatchMode { get; init; } = "any";
    public int Priority { get; init; }
    public IReadOnlyList<LiturgicalCondition>? Rules { get; init; }

    // Optional root-level shorthand constraints
    public string? CopticDate { get; init; }
    public CopticDateRangeRule? CopticRange { get; init; }
    public int? CopticDayOfMonth { get; init; }
    public IReadOnlyList<int>? ExcludeMonths { get; init; }
    public int? PaschaOffset { get; init; }
    public PaschaOffsetRangeRule? PaschaOffsetRange { get; init; }
    public IReadOnlyList<string>? Seasons { get; init; }
    public IReadOnlyList<string>? AgriculturalPeriods { get; init; }
    public IReadOnlyList<string>? DaysOfWeek { get; init; }
    public string? Tune { get; init; }
    public IReadOnlyList<string>? ServiceTypes { get; init; }
}

public readonly record struct RuleEvaluationResult(bool Matches, int Priority);
