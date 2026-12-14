using ChurchReader.Server.Calendar;
using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Hubs;

public sealed record MultilingualTitle(string En, string? Cop, string? Ar);

public sealed record CrossRefLinkInfo(
    string SectionId,
    string BookId,
    string BookTitleEn,
    string SectionTitleEn,
    string? SectionTitleAr);

public sealed record NextChunkPreview(
    string Id,
    string? Label,
    string SpeakerRole,
    string SectionTitleEn,
    string? FirstLineEn,
    string? FirstLineAr);

public sealed record LiveStatePayload(
    int Revision,
    string Mode,
    string Theme,
    MultilingualTitle ChurchTitle,
    string? CopticDateOverride,
    bool UseVespersNextDay,
    IReadOnlyDictionary<string, string> VariableOverrides,
    LiturgicalDayInfo LiturgicalDay,
    string? ActivePlaylistId,
    string? ActivePlaylistName,
    string? BookId,
    MultilingualTitle? BookTitle,
    IReadOnlyList<MultilingualTitle> SectionBreadcrumb,
    ResolvedChunkPayload? Chunk,
    string? PrevChunkId,
    string? NextChunkId,
    NextChunkPreview? NextChunkPreview,
    string? ActiveControllerId,
    string? ActiveControllerName,
    int ConnectedReaderCount,
    string UpdatedAt,
    bool ShowSilentPrayers = false,
    bool ShowInstructions = false,
    string? SeasonOverride = null,
    string? DayOfWeekOverride = null,
    IReadOnlyList<CrossRefLinkInfo>? CrossRefs = null,
    int? FlowPosition = null,
    int? FlowTotal = null,
    string? PrevSectionFirstChunkId = null,
    string? NextSectionFirstChunkId = null,
    string? NextSectionTitleEn = null,
    ActiveWindowState? ActiveWindow = null,
    SectionCommentaryInfo? ActiveSectionCommentary = null);

public sealed record SectionCommentaryInfo(
    string SectionId,
    string SectionTitleEn,
    string? SectionTitleAr,
    string? TextEn,
    string? TextAr);

public sealed record SetSectionCommentaryRequest(
    string? CommentaryEn,
    string? CommentaryAr);

public sealed record ActiveWindowState(
    string SectionId,
    int StartBlockIndex,
    int EndBlockIndex,
    int PageIndex,
    int TotalPages);

public sealed record SetLiveWindowRequest(
    string SectionId,
    int StartBlockIndex,
    int EndBlockIndex,
    int PageIndex,
    int TotalPages,
    string? SourceChunkId = null);

public sealed record SectionBlockStreamItem(
    int Index,
    string SourceChunkId,
    ChunkBlock Block,
    bool IsInaudible,
    bool IsSeasonal);

public sealed record SectionBlockStreamResponse(
    string BookId,
    string SectionId,
    string SectionTitleEn,
    string? SectionTitleAr,
    IReadOnlyList<string> Columns,
    IReadOnlyList<SectionBlockStreamItem> Blocks,
    string? PrevSectionId,
    string? NextSectionId,
    string? PrevSectionFirstChunkId,
    string? NextSectionFirstChunkId,
    string? NextSectionTitleEn);

public sealed record NavigateRequest(string ChunkId);
public sealed record SetModeRequest(string Mode);
public sealed record SetThemeRequest(string Theme);
public sealed record SetSilentPrayersRequest(bool ShowSilentPrayers);
public sealed record SetInstructionsRequest(bool ShowInstructions);
public sealed record SetCalendarOverrideRequest(
    string? CopticDateOverride,
    bool UseVespersNextDay,
    string? SeasonOverride = null,
    string? DayOfWeekOverride = null);
public sealed record SetVariableOverridesRequest(Dictionary<string, string>? Overrides);
public sealed record SetActivePlaylistRequest(string? PlaylistId, bool JumpToStart = true);
public sealed record StartBookFlowRequest(string BookId);
public sealed record SetSectionPinRequest(bool IsPinnedQuickJump);
public sealed record SetSectionRuleRequest(string? LiturgicalRuleJson);
public sealed record SetSectionSkipRequest(bool IsSkipped);
public sealed record QuickPinItem(
    string SectionId,
    string BookId,
    string TitleEn,
    string? TitleAr,
    string? TitleCop,
    string? FirstChunkId);
