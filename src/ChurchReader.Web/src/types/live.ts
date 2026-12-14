export interface MultilingualTitle {
  en: string;
  cop?: string | null;
  ar?: string | null;
}

export interface CopticDateDto {
  year: number;
  month: number;
  day: number;
  monthNameEn: string;
  monthNameAr: string;
  monthNameCop: string;
  mmDd: string;
  isoKey: string;
  formattedEn: string;
  formattedAr: string;
}

export interface LiturgicalDayInfo {
  gregorianDate: string;
  effectiveGregorianDate: string;
  useVespersNextDay: boolean;
  copticDate: CopticDateDto;
  dayOfWeek: string;
  tune: string;
  agriculturalPeriod: string;
  is29thCommemoration: boolean;
  paschaDate: string;
  paschaOffset: number;
  primarySeason: string;
  activeSeasons: string[];
  specialDayName?: string | null;
}

export interface ChunkBlock {
  type: string;
  speaker?: string | null;
  isInaudible?: boolean;
  en?: string | null;
  cop?: string | null;
  ar?: string | null;
  el?: string | null;
  crossRefSectionId?: string | null;
}

export interface LiturgicalVariableOptionDto {
  id: string;
  variableKey: string;
  priority: number;
  liturgicalRuleJson?: string | null;
  valueEn?: string | null;
  valueCop?: string | null;
  valueAr?: string | null;
}

export interface ResolvedTokenInfo {
  key: string;
  source: string;
  selectedOptionId?: string | null;
  valueEn?: string | null;
  valueCop?: string | null;
  valueAr?: string | null;
  availableOptions: LiturgicalVariableOptionDto[];
}

export interface ResolvedChunkPayload {
  id: string;
  sectionId: string;
  canonicalOrder: number;
  label?: string | null;
  speakerRole: string;
  isInaudible: boolean;
  isSeasonal: boolean;
  crossRefSectionId?: string | null;
  columns: string[];
  blocks: ChunkBlock[];
  resolvedTokens: ResolvedTokenInfo[];
}

export interface NextChunkPreview {
  id: string;
  label?: string | null;
  speakerRole: string;
  sectionTitleEn: string;
  firstLineEn?: string | null;
  firstLineAr?: string | null;
}

export interface CrossRefLinkInfo {
  sectionId: string;
  bookId: string;
  bookTitleEn: string;
  sectionTitleEn: string;
  sectionTitleAr?: string | null;
}

export interface ActiveWindowState {
  sectionId: string;
  startBlockIndex: number;
  endBlockIndex: number;
  pageIndex: number;
  totalPages: number;
}

export interface SectionBlockStreamItem {
  index: number;
  sourceChunkId: string;
  block: ChunkBlock;
  isInaudible: boolean;
  isSeasonal: boolean;
}

export interface SectionBlockStreamResponse {
  bookId: string;
  sectionId: string;
  sectionTitleEn: string;
  sectionTitleAr?: string | null;
  columns: string[];
  blocks: SectionBlockStreamItem[];
  prevSectionId?: string | null;
  nextSectionId?: string | null;
  prevSectionFirstChunkId?: string | null;
  nextSectionFirstChunkId?: string | null;
  nextSectionTitleEn?: string | null;
}

export interface SectionCommentaryInfo {
  sectionId: string;
  sectionTitleEn: string;
  sectionTitleAr?: string | null;
  textEn?: string | null;
  textAr?: string | null;
}

export interface LiveStatePayload {
  revision: number;
  mode: 'Reading' | 'Standby' | string;
  theme: 'warm-dark' | 'warm-light' | string;
  churchTitle: MultilingualTitle;
  copticDateOverride?: string | null;
  useVespersNextDay: boolean;
  variableOverrides: Record<string, string>;
  liturgicalDay: LiturgicalDayInfo;
  activePlaylistId?: string | null;
  activePlaylistName?: string | null;
  bookId?: string | null;
  bookTitle?: MultilingualTitle | null;
  sectionBreadcrumb: MultilingualTitle[];
  chunk?: ResolvedChunkPayload | null;
  prevChunkId?: string | null;
  nextChunkId?: string | null;
  nextChunkPreview?: NextChunkPreview | null;
  activeControllerId?: string | null;
  activeControllerName?: string | null;
  connectedReaderCount: number;
  updatedAt: string;
  showSilentPrayers?: boolean;
  showInstructions?: boolean;
  seasonOverride?: string | null;
  dayOfWeekOverride?: string | null;
  crossRefs?: CrossRefLinkInfo[];
  flowPosition?: number | null;
  flowTotal?: number | null;
  prevSectionFirstChunkId?: string | null;
  nextSectionFirstChunkId?: string | null;
  nextSectionTitleEn?: string | null;
  activeWindow?: ActiveWindowState | null;
  activeSectionCommentary?: SectionCommentaryInfo | null;
}

export interface ControlTransferEvent {
  previousControllerId?: string | null;
  previousControllerName?: string | null;
  newControllerId?: string | null;
  newControllerName?: string | null;
  revision: number;
}
