using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Data.ImportExport;

public sealed record BookPackageDto(
    string SchemaVersion,
    BookDto Book,
    IReadOnlyList<SectionPackageDto> Sections,
    IReadOnlyList<LiturgicalVariablePackageDto>? LiturgicalVariables = null,
    IReadOnlyList<ChurchProfileEntry>? ChurchProfile = null);

public sealed record BookDto(
    string Id,
    string TitleEn,
    string? TitleAr,
    string? TitleCop,
    string BookType,
    int CanonicalOrder,
    IReadOnlyList<string> DefaultColumns);

public sealed record SectionPackageDto(
    string Id,
    string? ParentSectionId,
    string TitleEn,
    string? TitleAr,
    string? TitleCop,
    int CanonicalOrder,
    string? SlotKey,
    string? LiturgicalRuleJson,
    bool IsPinnedQuickJump,
    string? SourcePageRange,
    IReadOnlyList<ChunkPackageDto> Chunks,
    string? CommentaryEn = null,
    string? CommentaryAr = null);

public sealed record ChunkPackageDto(
    string Id,
    int CanonicalOrder,
    string? Label,
    string SpeakerRole,
    bool IsInaudible,
    bool IsSeasonal,
    string? LiturgicalRuleJson,
    string? CrossRefSectionId,
    IReadOnlyList<string> Columns,
    IReadOnlyList<ChunkBlock> Blocks);

public sealed record LiturgicalVariablePackageDto(
    string Key,
    string? Description,
    string Category,
    IReadOnlyList<LiturgicalVariableOptionDto> Options);

public sealed record LiturgicalVariableOptionDto(
    string Id,
    int Priority,
    string? LiturgicalRuleJson,
    string? ValueEn,
    string? ValueCop,
    string? ValueAr);

public sealed record LibraryBackupDto(
    string SchemaVersion,
    IReadOnlyList<BookPackageDto> Books,
    IReadOnlyList<LiturgicalVariablePackageDto> LiturgicalVariables,
    IReadOnlyList<ChurchProfileEntry> ChurchProfile);
