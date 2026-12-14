import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { adminApi, type AuthStatusResponse } from '../api/adminApi';
import { AdminPage } from '../pages/AdminPage';
import type { LiveStatePayload } from '../types/live';

const activeAuth: AuthStatusResponse = {
  authenticated: true,
  controllerId: 'ctrl-1',
  controllerName: 'Lead Tablet',
  isActiveController: true,
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Lead Tablet'
};

const sampleLive: LiveStatePayload = {
  revision: 4,
  mode: 'Reading',
  theme: 'warm-dark',
  churchTitle: { en: 'ChurchReader' },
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
  activePlaylistId: 'pl-liturgy-st-basil',
  activePlaylistName: 'Liturgy of Saint Basil',
  bookId: 'euchologion',
  bookTitle: { en: 'The Holy Euchologion' },
  sectionBreadcrumb: [{ en: 'Liturgy of Saint Basil' }, { en: 'Prayer of Thanksgiving' }],
  chunk: {
    id: 'c-2',
    sectionId: 'sec-thanks',
    canonicalOrder: 20,
    label: 'Thanksgiving 2',
    speakerRole: 'P',
    isInaudible: false,
    isSeasonal: false,
    columns: ['en'],
    blocks: [{ type: 'verse', speaker: 'P', en: 'Let us give thanks to the beneficent and merciful God.' }],
    resolvedTokens: []
  },
  prevChunkId: 'c-1',
  nextChunkId: 'c-3',
  prevSectionFirstChunkId: 'sec-intro-1',
  nextSectionFirstChunkId: 'sec-psalm50-1',
  nextSectionTitleEn: 'Psalm 50',
  nextChunkPreview: {
    id: 'c-3',
    label: 'Thanksgiving 3',
    speakerRole: 'D',
    sectionTitleEn: 'Prayer of Thanksgiving',
    firstLineEn: 'Pray.',
    firstLineAr: 'صلوا.'
  },
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Lead Tablet',
  connectedReaderCount: 18,
  updatedAt: '2025-01-07T08:00:00Z'
};

describe('Admin Focus Mode (CR-34)', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('starts in zero-scroll Focus Mode with Back, Next, and Full View toggle, and switches cleanly to Full View and back', async () => {
    const nextSpy = vi.spyOn(adminApi, 'next').mockResolvedValue(sampleLive);
    const prevSpy = vi.spyOn(adminApi, 'prev').mockResolvedValue(sampleLive);

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={activeAuth}
          initialLiveState={sampleLive}
          initialQuickPins={[]}
          initialBooks={[]}
          initialReadings={[]}
          disableNetwork
        />
      </MemoryRouter>
    );

    // Defaults to Focus Mode (no busy TOC/Calendar bar)
    const root = screen.getByTestId('admin-workspace');
    expect(root).toHaveAttribute('data-view', 'focus');
    expect(screen.queryByTestId('toc-search-panel')).not.toBeInTheDocument();
    expect(screen.queryByTestId('coptic-calendar-bar')).not.toBeInTheDocument();

    expect(screen.getByTestId('focus-season-pill')).toHaveTextContent('29 Kiahk · Feast of the Nativity');
    expect(screen.getByTestId('focus-upnext')).toHaveTextContent('Pray.');

    // Back & Next controls work directly
    fireEvent.click(screen.getByTestId('nav-next-btn'));
    await waitFor(() => expect(nextSpy).toHaveBeenCalledTimes(1));

    fireEvent.click(screen.getByTestId('nav-prev-btn'));
    await waitFor(() => expect(prevSpy).toHaveBeenCalledTimes(1));

    // Keyboard shortcuts work in Focus Mode
    fireEvent.keyDown(window, { key: 'ArrowRight' });
    await waitFor(() => expect(nextSpy).toHaveBeenCalledTimes(2));

    fireEvent.keyDown(window, { key: 'ArrowLeft' });
    await waitFor(() => expect(prevSpy).toHaveBeenCalledTimes(2));

    // Switch to Full View
    fireEvent.click(screen.getByTestId('open-full-view-btn'));
    expect(screen.getByTestId('admin-workspace')).toHaveAttribute('data-view', 'full');
    expect(screen.getByTestId('toc-search-panel')).toBeInTheDocument();
    expect(screen.getByTestId('coptic-calendar-bar')).toBeInTheDocument();

    // Switch right back to Focus Mode
    fireEvent.click(screen.getByTestId('open-focus-mode-btn'));
    expect(screen.getByTestId('admin-workspace')).toHaveAttribute('data-view', 'focus');
    expect(screen.queryByTestId('toc-search-panel')).not.toBeInTheDocument();
  });

  it('supports 1-tap Skip Section and Prev Section buttons and Shift+Arrow shortcuts (CR-43)', async () => {
    const nextSecSpy = vi.spyOn(adminApi, 'nextSection').mockResolvedValue(sampleLive);
    const prevSecSpy = vi.spyOn(adminApi, 'prevSection').mockResolvedValue(sampleLive);

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={activeAuth}
          initialLiveState={sampleLive}
          initialQuickPins={[]}
          initialBooks={[]}
          initialReadings={[]}
          disableNetwork
        />
      </MemoryRouter>
    );

    const skipBtn = screen.getByTestId('nav-next-section-btn');
    const prevSecBtn = screen.getByTestId('nav-prev-section-btn');
    expect(skipBtn).toHaveAttribute('title', expect.stringContaining('Psalm 50'));

    fireEvent.click(skipBtn);
    await waitFor(() => expect(nextSecSpy).toHaveBeenCalledTimes(1));

    fireEvent.click(prevSecBtn);
    await waitFor(() => expect(prevSecSpy).toHaveBeenCalledTimes(1));

    fireEvent.keyDown(window, { key: 'ArrowRight', shiftKey: true });
    await waitFor(() => expect(nextSecSpy).toHaveBeenCalledTimes(2));

    fireEvent.keyDown(window, { key: 'ArrowLeft', shiftKey: true });
    await waitFor(() => expect(prevSecSpy).toHaveBeenCalledTimes(2));
  });

  it('keeps TOC hidden in Focus Mode, opens slide-over Quick Book TOC for the active book, jumps & auto-closes, and is also 1-tap accessible in Full View (CR-45)', async () => {
    const navSpy = vi.spyOn(adminApi, 'navigate').mockResolvedValue(sampleLive);

    const agpeyaLive: LiveStatePayload = {
      ...sampleLive,
      bookId: 'agpeya',
      bookTitle: { en: 'The Agpeya' },
      sectionBreadcrumb: [{ en: 'The Third Hour' }],
      chunk: {
        ...sampleLive.chunk!,
        id: 'agp-3-1',
        sectionId: 'sec-agp-3'
      }
    };

    const twoBooks = [
      { id: 'euchologion', titleEn: 'The Holy Euchologion', bookType: 'Liturgical', canonicalOrder: 10 },
      { id: 'agpeya', titleEn: 'The Agpeya', bookType: 'Liturgical', canonicalOrder: 15 }
    ];

    const agpeyaToc = {
      book: twoBooks[1],
      liturgicalDay: sampleLive.liturgicalDay,
      sections: [
        {
          id: 'sec-agp-3',
          titleEn: 'The Third Hour',
          canonicalOrder: 10,
          isPinnedQuickJump: false,
          matchesActiveDate: true,
          isSelectedForSlot: true,
          rulePriority: 0,
          chunks: [
            {
              id: 'agp-3-1',
              canonicalOrder: 10,
              label: 'Opening Prayer',
              speakerRole: 'C',
              isInaudible: false,
              isSeasonal: false,
              matchesActiveDate: true
            },
            {
              id: 'agp-3-2',
              canonicalOrder: 20,
              label: 'Psalm 19',
              speakerRole: 'C',
              isInaudible: false,
              isSeasonal: false,
              matchesActiveDate: true
            }
          ],
          children: []
        }
      ]
    };

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={activeAuth}
          initialLiveState={agpeyaLive}
          initialQuickPins={[]}
          initialBooks={twoBooks}
          initialToc={agpeyaToc}
          initialReadings={[]}
          disableNetwork
        />
      </MemoryRouter>
    );

    // Focus Mode hides TOC by default
    expect(screen.getByTestId('admin-workspace')).toHaveAttribute('data-view', 'focus');
    expect(screen.queryByTestId('quick-toc-drawer')).not.toBeInTheDocument();
    expect(screen.queryByTestId('toc-search-panel')).not.toBeInTheDocument();

    // Tap Book TOC in Focus Mode -> opens slide-over drawer on the active book (The Agpeya) without leaving Focus Mode
    fireEvent.click(screen.getByTestId('focus-open-toc-btn'));
    expect(screen.getByTestId('admin-workspace')).toHaveAttribute('data-view', 'focus');
    expect(screen.getByTestId('quick-toc-drawer')).toBeInTheDocument();
    expect(screen.getByTestId('book-selector')).toHaveValue('agpeya');

    // Tap Locate Live -> expands straight to active section, then tap Psalm 19 -> navigates & auto-closes drawer!
    fireEvent.click(screen.getByTestId('toc-locate-current-btn'));
    fireEvent.click(screen.getByTestId('toc-chunk-agp-3-2'));
    await waitFor(() => expect(navSpy).toHaveBeenCalledWith('agp-3-2'));
    expect(screen.queryByTestId('quick-toc-drawer')).not.toBeInTheDocument();

    // Switch to Full View -> 1-tap Book TOC button in banner opens drawer there too, and Escape closes it
    fireEvent.click(screen.getByTestId('open-full-view-btn'));
    expect(screen.getByTestId('admin-workspace')).toHaveAttribute('data-view', 'full');
    fireEvent.click(screen.getByTestId('full-open-toc-btn'));
    expect(screen.getByTestId('quick-toc-drawer')).toBeInTheDocument();

    fireEvent.keyDown(window, { key: 'Escape' });
    expect(screen.queryByTestId('quick-toc-drawer')).not.toBeInTheDocument();
  });
});
