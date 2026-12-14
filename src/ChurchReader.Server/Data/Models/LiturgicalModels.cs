namespace ChurchReader.Server.Data.Models;

public sealed record BookRecord(
    string Id,
    string TitleEn,
    string? TitleAr,
    string? TitleCop,
    string BookType,
    int CanonicalOrder,
    string DefaultColumnsJson);

public sealed record SectionRecord(
    string Id,
    string BookId,
    string? ParentSectionId,
    string TitleEn,
    string? TitleAr,
    string? TitleCop,
    int CanonicalOrder,
    string? SlotKey,
    string? LiturgicalRuleJson,
    bool IsPinnedQuickJump,
    string? SourcePageRange,
    bool IsSkipped = false,
    string? CommentaryEn = null,
    string? CommentaryAr = null);

public sealed record SectionTreeNode(
    SectionRecord Section,
    IReadOnlyList<SectionTreeNode> Children,
    int ChunkCount);

public sealed record ChunkRecord(
    string Id,
    string SectionId,
    int CanonicalOrder,
    string? Label,
    string SpeakerRole,
    bool IsInaudible,
    bool IsSeasonal,
    string? LiturgicalRuleJson,
    string? CrossRefSectionId,
    string ColumnsJson,
    string BlocksJson);

public sealed record ChunkBlock(
    string Type,
    string? Speaker = null,
    bool IsInaudible = false,
    string? En = null,
    string? Cop = null,
    string? Ar = null,
    string? El = null,
    string? CrossRefSectionId = null);

public sealed record ChunkWithContext(
    BookRecord Book,
    IReadOnlyList<SectionRecord> SectionPath,
    ChunkRecord Chunk);

public sealed record LiturgicalVariableRecord(
    string Key,
    string? Description,
    string Category);

public sealed record LiturgicalVariableOptionRecord(
    string Id,
    string VariableKey,
    int Priority,
    string? LiturgicalRuleJson,
    string? ValueEn,
    string? ValueCop,
    string? ValueAr);

public sealed record ChurchProfileEntry(
    string Key,
    string? ValueEn,
    string? ValueCop,
    string? ValueAr);

public sealed record PlaylistRecord(
    string Id,
    string Name,
    string? Description,
    string CreatedAt);

public sealed record PlaylistItemRecord(
    string Id,
    string PlaylistId,
    string SectionId,
    int SortOrder,
    bool IsSkipped);

public sealed record LiveStateRecord(
    string? ActiveChunkId,
    string? ActivePlaylistId,
    string Mode,
    string Theme,
    string? CopticDateOverride,
    bool UseVespersNextDay,
    string? VariableOverridesJson,
    string? ActiveControllerId,
    string? ActiveControllerName,
    int Revision,
    string UpdatedAt,
    bool ShowSilentPrayers = false,
    bool ShowInstructions = false,
    string? SeasonOverride = null,
    string? DayOfWeekOverride = null,
    string? ActiveWindowJson = null);
