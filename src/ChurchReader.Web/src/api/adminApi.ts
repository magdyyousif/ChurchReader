import type { ChunkBlock, LiturgicalDayInfo, LiveStatePayload, SectionBlockStreamResponse } from '../types/live';

export interface AuthStatusResponse {
  authenticated: boolean;
  controllerId?: string | null;
  controllerName?: string | null;
  isActiveController: boolean;
  activeControllerId?: string | null;
  activeControllerName?: string | null;
}

export interface BookSummary {
  id: string;
  titleEn: string;
  titleAr?: string | null;
  titleCop?: string | null;
  bookType: string;
  canonicalOrder: number;
}

export interface CopticSeasonDefinition {
  id: string;
  nameEn: string;
  nameAr: string;
  category: string;
  typicalDates: string;
  sampleCopticDate?: string | null;
  impliedSeasons: string[];
}

export interface AgriculturalPeriodDefinition {
  id: string;
  nameEn: string;
  nameAr: string;
  copticRange: string;
}

export interface SeasonCatalogResponse {
  seasons: CopticSeasonDefinition[];
  agriculturalPeriods: AgriculturalPeriodDefinition[];
}

export interface TocChunkSummary {
  id: string;
  canonicalOrder: number;
  label?: string | null;
  speakerRole: string;
  isInaudible: boolean;
  isSeasonal: boolean;
  matchesActiveDate: boolean;
  isInstructionOnly?: boolean;
  liturgicalRuleJson?: string | null;
}

export interface TocSectionNode {
  id: string;
  parentSectionId?: string | null;
  titleEn: string;
  titleAr?: string | null;
  titleCop?: string | null;
  canonicalOrder: number;
  slotKey?: string | null;
  isPinnedQuickJump: boolean;
  sourcePageRange?: string | null;
  matchesActiveDate: boolean;
  isSelectedForSlot: boolean;
  rulePriority: number;
  chunks: TocChunkSummary[];
  children: TocSectionNode[];
  liturgicalRuleJson?: string | null;
  isSkipped?: boolean;
  hasCommentary?: boolean;
}

export interface EvaluatedBookToc {
  book: BookSummary;
  liturgicalDay: LiturgicalDayInfo;
  sections: TocSectionNode[];
}

export interface DailyReadingItem {
  book: BookSummary;
  section: {
    id: string;
    titleEn: string;
    titleAr?: string | null;
    sourcePageRange?: string | null;
  };
  chunks: TocChunkSummary[];
}

export interface SearchHit {
  chunkId: string;
  bookId: string;
  bookTitleEn: string;
  bookTitleAr?: string | null;
  sectionId: string;
  sectionTitleEn: string;
  sectionTitleAr?: string | null;
  chunkLabel?: string | null;
  speakerRole: string;
  snippet: string;
}

export interface QuickPinItem {
  sectionId: string;
  bookId: string;
  titleEn: string;
  titleAr?: string | null;
  titleCop?: string | null;
  firstChunkId?: string | null;
}

export interface PlaylistSummary {
  id: string;
  name: string;
  description?: string | null;
  createdAt: string;
  itemCount: number;
  activeItemCount: number;
}

export interface PlaylistItemDetail {
  id: string;
  playlistId: string;
  sectionId: string;
  bookId: string;
  bookTitleEn: string;
  sectionTitleEn: string;
  sectionTitleAr?: string | null;
  sortOrder: number;
  isSkipped: boolean;
  chunkCount: number;
  firstChunkId?: string | null;
}

export interface PlaylistWithItems {
  playlist: {
    id: string;
    name: string;
    description?: string | null;
    createdAt: string;
  };
  items: PlaylistItemDetail[];
}

export interface UpsertPlaylistRequest {
  id?: string | null;
  name: string;
  description?: string | null;
  items: { sectionId: string; isSkipped: boolean }[];
}

export interface EditableChunkDto {
  id: string;
  sectionId: string;
  canonicalOrder: number;
  label?: string | null;
  speakerRole: string;
  isInaudible: boolean;
  isSeasonal: boolean;
  liturgicalRuleJson?: string | null;
  crossRefSectionId?: string | null;
  columns: string[];
  blocks: ChunkBlock[];
  hasNextChunkInSection: boolean;
}

export interface UpdateChunkRequest {
  label?: string | null;
  speakerRole: string;
  isInaudible: boolean;
  isSeasonal: boolean;
  liturgicalRuleJson?: string | null;
  crossRefSectionId?: string | null;
  columns: string[];
  blocks: ChunkBlock[];
  pushLiveIfActive: boolean;
}

export interface ChurchProfileEntry {
  key: string;
  valueEn?: string | null;
  valueCop?: string | null;
  valueAr?: string | null;
}

export interface VariableResolvedSummary {
  key: string;
  source: string;
  selectedOptionId?: string | null;
  valueEn?: string | null;
  valueCop?: string | null;
  valueAr?: string | null;
  availableOptions: {
    id: string;
    variableKey: string;
    priority: number;
    liturgicalRuleJson?: string | null;
    valueEn?: string | null;
    valueCop?: string | null;
    valueAr?: string | null;
  }[];
}

async function fetchJson<T>(url: string, init?: RequestInit): Promise<T> {
  const resp = await fetch(url, {
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) },
    ...init
  });
  if (!resp.ok) {
    let message = `Request failed (${resp.status})`;
    try {
      const data = (await resp.json()) as { error?: string };
      if (data?.error) message = data.error;
    } catch {
      // ignore non-json error body
    }
    const err = new Error(message) as Error & { status?: number };
    err.status = resp.status;
    throw err;
  }
  return (await resp.json()) as T;
}

export const adminApi = {
  getAuthStatus: () => fetchJson<AuthStatusResponse>('/api/auth/me'),
  login: (pin: string, deviceName: string) =>
    fetchJson<AuthStatusResponse>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ pin, deviceName })
    }),
  logout: () => fetchJson<{ loggedOut: boolean }>('/api/auth/logout', { method: 'POST' }),
  takeOverControl: () => fetchJson<AuthStatusResponse>('/api/admin/take-over', { method: 'POST' }),

  navigate: (chunkId: string) =>
    fetchJson<LiveStatePayload>('/api/admin/live/navigate', {
      method: 'POST',
      body: JSON.stringify({ chunkId })
    }),
  next: () => fetchJson<LiveStatePayload>('/api/admin/live/next', { method: 'POST' }),
  prev: () => fetchJson<LiveStatePayload>('/api/admin/live/prev', { method: 'POST' }),
  nextSection: () => fetchJson<LiveStatePayload>('/api/admin/live/next-section', { method: 'POST' }),
  prevSection: () => fetchJson<LiveStatePayload>('/api/admin/live/prev-section', { method: 'POST' }),
  getSectionStream: (sectionId: string) =>
    fetchJson<SectionBlockStreamResponse>(`/api/sections/${encodeURIComponent(sectionId)}/stream`),
  setLiveWindow: (req: {
    sectionId: string;
    startBlockIndex: number;
    endBlockIndex: number;
    pageIndex: number;
    totalPages: number;
    sourceChunkId?: string | null;
  }) =>
    fetchJson<LiveStatePayload>('/api/admin/live/window', {
      method: 'POST',
      body: JSON.stringify(req)
    }),
  setMode: (mode: 'Reading' | 'Standby') =>
    fetchJson<LiveStatePayload>('/api/admin/live/mode', {
      method: 'POST',
      body: JSON.stringify({ mode })
    }),
  setTheme: (theme: 'warm-dark' | 'warm-light') =>
    fetchJson<LiveStatePayload>('/api/admin/live/theme', {
      method: 'POST',
      body: JSON.stringify({ theme })
    }),
  setShowSilentPrayers: (showSilentPrayers: boolean) =>
    fetchJson<LiveStatePayload>('/api/admin/live/silent-prayers', {
      method: 'POST',
      body: JSON.stringify({ showSilentPrayers })
    }),
  setShowInstructions: (showInstructions: boolean) =>
    fetchJson<LiveStatePayload>('/api/admin/live/instructions', {
      method: 'POST',
      body: JSON.stringify({ showInstructions })
    }),
  setCalendarOverride: (
    copticDateOverride: string | null,
    useVespersNextDay: boolean,
    seasonOverride?: string | null,
    dayOfWeekOverride?: string | null
  ) =>
    fetchJson<LiveStatePayload>('/api/admin/live/calendar', {
      method: 'POST',
      body: JSON.stringify({
        copticDateOverride,
        useVespersNextDay,
        seasonOverride: seasonOverride ?? null,
        dayOfWeekOverride: dayOfWeekOverride ?? null
      })
    }),
  getSeasons: () => fetchJson<SeasonCatalogResponse>('/api/calendar/seasons'),
  setVariableOverrides: (overrides: Record<string, string>) =>
    fetchJson<LiveStatePayload>('/api/admin/live/variables', {
      method: 'POST',
      body: JSON.stringify({ overrides })
    }),

  getBooks: () => fetchJson<BookSummary[]>('/api/books'),
  getBookToc: (
    bookId: string,
    params?: {
      copticDate?: string | null;
      vespers?: boolean;
      seasonOverride?: string | null;
      dayOfWeekOverride?: string | null;
    }
  ) => {
    const qs = new URLSearchParams();
    if (params?.copticDate) qs.set('copticDate', params.copticDate);
    if (params?.vespers) qs.set('vespers', 'true');
    if (params?.seasonOverride) qs.set('seasonOverride', params.seasonOverride);
    if (params?.dayOfWeekOverride) qs.set('dayOfWeekOverride', params.dayOfWeekOverride);
    const suffix = qs.toString() ? `?${qs.toString()}` : '';
    return fetchJson<EvaluatedBookToc>(`/api/books/${encodeURIComponent(bookId)}/toc${suffix}`);
  },
  getTodayReadings: (params?: {
    copticDate?: string | null;
    vespers?: boolean;
    seasonOverride?: string | null;
    dayOfWeekOverride?: string | null;
  }) => {
    const qs = new URLSearchParams();
    if (params?.copticDate) qs.set('copticDate', params.copticDate);
    if (params?.vespers) qs.set('vespers', 'true');
    if (params?.seasonOverride) qs.set('seasonOverride', params.seasonOverride);
    if (params?.dayOfWeekOverride) qs.set('dayOfWeekOverride', params.dayOfWeekOverride);
    const suffix = qs.toString() ? `?${qs.toString()}` : '';
    return fetchJson<{ liturgicalDay: LiturgicalDayInfo; readings: DailyReadingItem[] }>(
      `/api/calendar/today-readings${suffix}`
    );
  },
  getQuickPins: () => fetchJson<QuickPinItem[]>('/api/pins'),
  getSectionFirstChunk: (sectionId: string) =>
    fetchJson<{ sectionId: string; chunkId: string; label?: string | null }>(
      `/api/sections/${encodeURIComponent(sectionId)}/first-chunk`
    ),
  search: (q: string, bookId?: string) => {
    const qs = new URLSearchParams({ q });
    if (bookId) qs.set('bookId', bookId);
    return fetchJson<SearchHit[]>(`/api/search?${qs.toString()}`);
  },

  getPlaylists: () => fetchJson<PlaylistSummary[]>('/api/playlists'),
  getPlaylist: (id: string) => fetchJson<PlaylistWithItems>(`/api/playlists/${encodeURIComponent(id)}`),
  createPlaylist: (req: UpsertPlaylistRequest) =>
    fetchJson<PlaylistWithItems>('/api/admin/playlists', {
      method: 'POST',
      body: JSON.stringify(req)
    }),
  updatePlaylist: (id: string, req: UpsertPlaylistRequest) =>
    fetchJson<PlaylistWithItems>(`/api/admin/playlists/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: JSON.stringify(req)
    }),
  deletePlaylist: (id: string) =>
    fetchJson<{ deleted: boolean }>(`/api/admin/playlists/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  setActivePlaylist: (playlistId: string | null, jumpToStart = true) =>
    fetchJson<LiveStatePayload>('/api/admin/live/playlist', {
      method: 'POST',
      body: JSON.stringify({ playlistId, jumpToStart })
    }),
  startBookFlow: (bookId: string) =>
    fetchJson<LiveStatePayload>('/api/admin/live/start-book', {
      method: 'POST',
      body: JSON.stringify({ bookId })
    }),

  getEditableChunk: (chunkId: string) =>
    fetchJson<EditableChunkDto>(`/api/admin/chunks/${encodeURIComponent(chunkId)}`),
  updateChunk: (chunkId: string, req: UpdateChunkRequest) =>
    fetchJson<EditableChunkDto>(`/api/admin/chunks/${encodeURIComponent(chunkId)}`, {
      method: 'PUT',
      body: JSON.stringify(req)
    }),
  splitChunk: (chunkId: string, splitAtBlockIndex: number, newChunkLabel?: string) =>
    fetchJson<{ firstChunk: EditableChunkDto; secondChunk: EditableChunkDto }>(
      `/api/admin/chunks/${encodeURIComponent(chunkId)}/split`,
      {
        method: 'POST',
        body: JSON.stringify({ splitAtBlockIndex, newChunkLabel })
      }
    ),
  mergeWithNextChunk: (chunkId: string) =>
    fetchJson<EditableChunkDto>(`/api/admin/chunks/${encodeURIComponent(chunkId)}/merge-next`, {
      method: 'POST'
    }),

  getProfile: () => fetchJson<ChurchProfileEntry[]>('/api/profile'),
  updateProfile: (entries: ChurchProfileEntry[]) =>
    fetchJson<ChurchProfileEntry[]>('/api/profile', {
      method: 'PUT',
      body: JSON.stringify(entries)
    }),
  getVariables: () =>
    fetchJson<{ liturgicalDay: LiturgicalDayInfo; variables: VariableResolvedSummary[] }>('/api/variables'),
  exportLibrary: () => fetchJson<unknown>('/api/admin/export-library'),
  importLibrary: (backup: unknown) =>
    fetchJson<{ imported: boolean; bookCount: number }>('/api/admin/import-library', {
      method: 'POST',
      body: JSON.stringify(backup)
    }),
  importBook: (pkg: unknown) =>
    fetchJson<{ imported: boolean; bookId: string }>('/api/admin/import-book', {
      method: 'POST',
      body: JSON.stringify(pkg)
    }),
  setSectionPin: (sectionId: string, isPinnedQuickJump: boolean) =>
    fetchJson<{ sectionId: string; isPinnedQuickJump: boolean }>(
      `/api/admin/sections/${encodeURIComponent(sectionId)}/pin`,
      {
        method: 'PUT',
        body: JSON.stringify({ isPinnedQuickJump })
      }
    ),
  setSectionRule: (sectionId: string, liturgicalRuleJson: string | null) =>
    fetchJson<{ sectionId: string; liturgicalRuleJson: string | null }>(
      `/api/admin/sections/${encodeURIComponent(sectionId)}/rule`,
      {
        method: 'PUT',
        body: JSON.stringify({ liturgicalRuleJson })
      }
    ),
  setSectionSkipped: (sectionId: string, isSkipped: boolean) =>
    fetchJson<{ sectionId: string; isSkipped: boolean }>(
      `/api/admin/sections/${encodeURIComponent(sectionId)}/skip`,
      {
        method: 'PUT',
        body: JSON.stringify({ isSkipped })
      }
    ),
  getSectionCommentary: (sectionId: string) =>
    fetchJson<{
      sectionId: string;
      titleEn: string;
      titleAr?: string | null;
      commentaryEn?: string | null;
      commentaryAr?: string | null;
    }>(`/api/sections/${encodeURIComponent(sectionId)}/commentary`),
  setSectionCommentary: (sectionId: string, commentaryEn: string | null, commentaryAr: string | null) =>
    fetchJson<{
      sectionId: string;
      titleEn?: string | null;
      titleAr?: string | null;
      commentaryEn?: string | null;
      commentaryAr?: string | null;
    }>(`/api/admin/sections/${encodeURIComponent(sectionId)}/commentary`, {
      method: 'PUT',
      body: JSON.stringify({ commentaryEn, commentaryAr })
    })
};
