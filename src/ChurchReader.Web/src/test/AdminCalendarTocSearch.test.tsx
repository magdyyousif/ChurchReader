import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import {
  adminApi,
  type AuthStatusResponse,
  type BookSummary,
  type DailyReadingItem,
  type EvaluatedBookToc
} from '../api/adminApi';
import { AdminPage } from '../pages/AdminPage';
import type { LiveStatePayload } from '../types/live';

const auth: AuthStatusResponse = {
  authenticated: true,
  controllerId: 'ctrl-1',
  controllerName: 'Lead iPad',
  isActiveController: true,
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Lead iPad'
};

const sampleBooks: BookSummary[] = [
  { id: 'euchologion', titleEn: 'The Holy Euchologion', titleAr: 'الخولاجي المقدس', bookType: 'Liturgical', canonicalOrder: 10 },
  { id: 'katameros', titleEn: 'Annual Katameros', titleAr: 'القطمارس السنوي', bookType: 'DailyReadings', canonicalOrder: 20 }
];

const sampleLive: LiveStatePayload = {
  revision: 3,
  mode: 'Reading',
  theme: 'warm-dark',
  churchTitle: { en: 'ChurchReader' },
  copticDateOverride: '1741-04-29',
  useVespersNextDay: false,
  variableOverrides: {},
  liturgicalDay: {
    gregorianDate: '2025-01-07',
    effectiveGregorianDate: '2025-01-07',
    useVespersNextDay: false,
    copticDate: {
      year: 1741,
      month: 4,
      day: 29,
      monthNameEn: 'Kiahk',
      monthNameAr: 'كيهك',
      monthNameCop: 'Ⲭⲟⲓⲁⲕ',
      mmDd: '04-29',
      isoKey: '1741-04-29',
      formattedEn: '29 Kiahk 1741',
      formattedAr: '29 كيهك 1741'
    },
    dayOfWeek: 'Tuesday',
    tune: 'Adam',
    agriculturalPeriod: 'SeedsAndHerbs',
    is29thCommemoration: true,
    paschaDate: '2025-04-20',
    paschaOffset: -103,
    primarySeason: 'NativityFeast',
    activeSeasons: ['NativityFeast'],
    specialDayName: 'Feast of the Nativity'
  },
  bookId: 'euchologion',
  bookTitle: { en: 'The Holy Euchologion' },
  sectionBreadcrumb: [{ en: 'Vespers & Matins Incense' }],
  chunk: {
    id: 'euch-thanks-01',
    sectionId: 'sec-thanksgiving',
    canonicalOrder: 10,
    label: 'Opening',
    speakerRole: 'P',
    isInaudible: false,
    isSeasonal: false,
    columns: ['en'],
    blocks: [{ type: 'verse', speaker: 'P', en: 'Let us give thanks' }],
    resolvedTokens: []
  },
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Lead iPad',
  connectedReaderCount: 12,
  updatedAt: '2025-01-07T08:00:00Z'
};

const sampleToc: EvaluatedBookToc = {
  book: sampleBooks[0],
  liturgicalDay: sampleLive.liturgicalDay,
  sections: [
    {
      id: 'svc-vespers',
      titleEn: 'Vespers & Matins Incense',
      titleAr: 'رفع بخور عشية وباكر',
      canonicalOrder: 10,
      isPinnedQuickJump: false,
      matchesActiveDate: true,
      isSelectedForSlot: true,
      rulePriority: 0,
      chunks: [],
      children: [
        {
          id: 'sec-gospel-annual',
          parentSectionId: 'svc-vespers',
          titleEn: 'Gospel Response (Annual)',
          canonicalOrder: 30,
          slotKey: 'vespers.gospel-response',
          isPinnedQuickJump: false,
          matchesActiveDate: false,
          isSelectedForSlot: false,
          rulePriority: 10,
          chunks: [{ id: 'c-ann', canonicalOrder: 10, label: 'Annual', speakerRole: 'C', isInaudible: false, isSeasonal: true, matchesActiveDate: false }],
          children: []
        },
        {
          id: 'sec-gospel-nativity',
          parentSectionId: 'svc-vespers',
          titleEn: 'Gospel Response (Nativity)',
          canonicalOrder: 30,
          slotKey: 'vespers.gospel-response',
          isPinnedQuickJump: false,
          matchesActiveDate: true,
          isSelectedForSlot: true,
          rulePriority: 90,
          chunks: [{ id: 'c-nat', canonicalOrder: 10, label: 'Nativity Gospel', speakerRole: 'C', isInaudible: false, isSeasonal: true, matchesActiveDate: true }],
          children: []
        },
        {
          id: 'sec-gospel-lent',
          parentSectionId: 'svc-vespers',
          titleEn: 'Gospel Response (Great Lent)',
          canonicalOrder: 30,
          slotKey: 'vespers.gospel-response',
          isPinnedQuickJump: false,
          matchesActiveDate: false,
          isSelectedForSlot: false,
          rulePriority: 70,
          chunks: [{ id: 'c-lent', canonicalOrder: 10, label: 'Lent', speakerRole: 'C', isInaudible: false, isSeasonal: true, matchesActiveDate: false }],
          children: []
        }
      ]
    }
  ]
};

const sampleReadings: DailyReadingItem[] = [
  {
    book: sampleBooks[1],
    section: { id: 'kat-04-29', titleEn: '29 Kiahk — Feast of the Nativity Gospel', titleAr: '٢٩ كيهك' },
    chunks: [{ id: 'kat-04-29-01', canonicalOrder: 10, label: 'Gospel', speakerRole: 'R', isInaudible: false, isSeasonal: true, matchesActiveDate: true }]
  }
];

describe('Admin Coptic Calendar Bar, Ordered TOC & Search', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('displays Coptic date/season, folds non-matching seasonal variants into Other Seasons, and jumps via Today Readings', async () => {
    const navSpy = vi.spyOn(adminApi, 'navigate').mockResolvedValue(sampleLive);
    const calSpy = vi.spyOn(adminApi, 'setCalendarOverride').mockResolvedValue(sampleLive);

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={auth}
          initialLiveState={sampleLive}
          initialQuickPins={[]}
          initialBooks={sampleBooks}
          initialToc={sampleToc}
          initialReadings={sampleReadings}
          initialViewMode="full"
          disableNetwork
        />
      </MemoryRouter>
    );

    expect(screen.getByTestId('coptic-date-label')).toHaveTextContent('29 Kiahk 1741');
    expect(screen.getByTestId('coptic-season-badge')).toHaveTextContent('Feast of the Nativity');
    expect(screen.getByTestId('coptic-override-pill')).toBeInTheDocument();

    // By default, all sections start collapsed to the high-level list
    expect(screen.getByTestId('toc-toggle-svc-vespers')).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByTestId('toc-chunk-c-nat')).not.toBeInTheDocument();
    expect(screen.getByTestId('toc-collapse-all-btn')).toBeDisabled();

    // Expanding all reveals all sections and chunks in exact canonical book order (Annual, Nativity, Lent)
    fireEvent.click(screen.getByTestId('toc-expand-all-btn'));
    expect(screen.getByTestId('toc-toggle-svc-vespers')).toHaveAttribute('aria-expanded', 'true');
    const renderedChunks = screen.getAllByTestId(/^toc-chunk-/);
    expect(renderedChunks.map((el) => el.getAttribute('data-testid'))).toEqual([
      'toc-chunk-c-ann',
      'toc-chunk-c-nat',
      'toc-chunk-c-lent'
    ]);

    // Enabling "Collapse non-matching seasonal variants" folds Annual + Lent under "Other Seasons (2)"
    fireEvent.click(screen.getByTestId('toggle-group-seasonal-slots'));
    expect(screen.getByTestId('toc-chunk-c-nat')).toBeInTheDocument();
    expect(screen.queryByTestId('toc-chunk-c-ann')).not.toBeInTheDocument();
    expect(screen.getByTestId('other-seasons-toggle-vespers.gospel-response')).toHaveTextContent('Other Seasons (2)');

    // Expanding "Other Seasons (2)" reveals Annual & Lent variants
    fireEvent.click(screen.getByTestId('other-seasons-toggle-vespers.gospel-response'));
    expect(screen.getByTestId('toc-chunk-c-ann')).toBeInTheDocument();
    expect(screen.getByTestId('toc-chunk-c-lent')).toBeInTheDocument();

    // Collapse All returns to the high-level list of sections
    fireEvent.click(screen.getByTestId('toc-collapse-all-btn'));
    expect(screen.getByTestId('toc-toggle-svc-vespers')).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByTestId('toc-chunk-c-nat')).not.toBeInTheDocument();

    // Toggling Silent Prayers calls setShowSilentPrayers(true)
    const silentSpy = vi.spyOn(adminApi, 'setShowSilentPrayers').mockResolvedValue({
      ...sampleLive,
      showSilentPrayers: true
    });
    expect(screen.getByTestId('toggle-silent-prayers-btn')).toHaveTextContent('Silent Prayers: Skipped');
    fireEvent.click(screen.getByTestId('toggle-silent-prayers-btn'));
    await waitFor(() => expect(silentSpy).toHaveBeenCalledWith(true));

    // 1-tap Today's Readings jumps directly to Katameros reading
    fireEvent.click(screen.getByTestId('today-reading-kat-04-29'));
    await waitFor(() => expect(navSpy).toHaveBeenCalledWith('kat-04-29-01'));

    // Select a Day of Week override directly from the Day dropdown
    fireEvent.change(screen.getByTestId('dow-override-select'), { target: { value: 'Wednesday' } });
    await waitFor(() => expect(calSpy).toHaveBeenCalledWith('1741-04-29', false, null, 'Wednesday'));

    // Select a Church Season override directly from the Season dropdown
    fireEvent.change(screen.getByTestId('season-override-select'), { target: { value: 'GreatLent' } });
    await waitFor(() => expect(calSpy).toHaveBeenCalledWith('1741-04-29', false, 'GreatLent', null));

    // Open calendar modal and pick 11 Touba preset
    fireEvent.click(screen.getByTestId('open-calendar-modal-btn'));
    fireEvent.click(screen.getByTestId('preset-1741-05-11'));
    await waitFor(() => expect(calSpy).toHaveBeenCalledWith('1741-05-11', false, null, null));
  });

  it('performs instant multilingual search and jumps to selected hit', async () => {
    const searchSpy = vi.spyOn(adminApi, 'search').mockResolvedValue([
      {
        chunkId: 'euch-psalm150-01',
        bookId: 'euchologion',
        bookTitleEn: 'The Holy Euchologion',
        sectionId: 'sec-psalm-150',
        sectionTitleEn: 'Psalm 150',
        speakerRole: 'C',
        snippet: '<mark>هلليلويا</mark> سبحوا الله'
      }
    ]);
    const navSpy = vi.spyOn(adminApi, 'navigate').mockResolvedValue(sampleLive);

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={auth}
          initialLiveState={sampleLive}
          initialQuickPins={[]}
          initialBooks={sampleBooks}
          initialToc={sampleToc}
          initialReadings={sampleReadings}
          initialViewMode="full"
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.click(screen.getByTestId('tab-search'));
    fireEvent.change(screen.getByTestId('search-input'), { target: { value: 'هلليلويا' } });

    await waitFor(() => expect(searchSpy).toHaveBeenCalledWith('هلليلويا', undefined));
    const hitBtn = await screen.findByTestId('search-hit-euch-psalm150-01');
    fireEvent.click(hitBtn);

    await waitFor(() => expect(navSpy).toHaveBeenCalledWith('euch-psalm150-01'));
  });
});
