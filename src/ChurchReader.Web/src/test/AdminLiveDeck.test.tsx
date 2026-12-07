import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { adminApi, type AuthStatusResponse, type QuickPinItem } from '../api/adminApi';
import { AdminPage } from '../pages/AdminPage';
import type { LiveStatePayload } from '../types/live';

const activeAuth: AuthStatusResponse = {
  authenticated: true,
  controllerId: 'ctrl-1',
  controllerName: 'Deacon iPad',
  isActiveController: true,
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Deacon iPad'
};

const samplePins: QuickPinItem[] = [
  {
    sectionId: 'sec-thanksgiving',
    bookId: 'euchologion',
    titleEn: 'Prayer of Thanksgiving',
    firstChunkId: 'euch-thanks-01'
  },
  {
    sectionId: 'sec-psalm-150',
    bookId: 'euchologion',
    titleEn: 'Psalm 150',
    firstChunkId: 'euch-psalm150-01'
  }
];

function makeLiveState(chunkId: string, revision: number, overrides: Partial<LiveStatePayload> = {}): LiveStatePayload {
  return {
    revision,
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
      activeSeasons: ['NativityFeast']
    },
    bookId: 'euchologion',
    bookTitle: { en: 'The Holy Euchologion' },
    sectionBreadcrumb: [{ en: 'Liturgy of Saint Basil' }],
    chunk: {
      id: chunkId,
      sectionId: 'sec-reconciliation',
      canonicalOrder: 10,
      label: 'Litany of Fathers',
      speakerRole: 'P',
      isInaudible: false,
      isSeasonal: true,
      crossRefSectionId: 'sec-psalm-150',
      columns: ['en', 'ar'],
      blocks: [
        { type: 'verse', speaker: 'P', en: 'for Thou was born and saved us', ar: 'لأنك ولدت وخلصتنا' }
      ],
      resolvedTokens: [
        {
          key: 'ChristAction',
          source: 'Seasonal',
          selectedOptionId: 'christ-nativity',
          valueEn: 'was born',
          valueCop: 'ⲁⲩⲙⲁⲥⲕ',
          valueAr: 'ولدت',
          availableOptions: [
            { id: 'christ-nativity', variableKey: 'ChristAction', priority: 100, valueEn: 'was born', valueAr: 'ولدت' },
            { id: 'christ-risen', variableKey: 'ChristAction', priority: 80, valueEn: 'has risen', valueAr: 'قمت' }
          ]
        }
      ]
    },
    prevChunkId: 'prev-1',
    nextChunkId: 'next-1',
    nextChunkPreview: {
      id: 'next-1',
      label: 'Next Stanza',
      speakerRole: 'C',
      sectionTitleEn: 'Litany of the Seasons',
      firstLineEn: 'Graciously accord O Lord...',
      firstLineAr: 'تفضل يا رب...'
    },
    activeControllerId: 'ctrl-1',
    activeControllerName: 'Deacon iPad',
    connectedReaderCount: 15,
    updatedAt: '2025-01-07T08:00:00Z',
    ...overrides
  };
}

describe('AdminPage Live Operating Deck', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('tracks Jump Back stack across Quick-Pin and Cross-Reference jumps and returns cleanly in LIFO order', async () => {
    const navSpy = vi.spyOn(adminApi, 'navigate').mockResolvedValue(makeLiveState('euch-psalm150-01', 2));
    vi.spyOn(adminApi, 'getSectionFirstChunk').mockResolvedValue({
      sectionId: 'sec-psalm-150',
      chunkId: 'euch-psalm150-01'
    });

    const { rerender } = render(
      <MemoryRouter>
        <AdminPage
          initialAuth={activeAuth}
          initialLiveState={makeLiveState('euch-basil-fathers-01', 1)}
          initialQuickPins={samplePins}
          initialViewMode="full"
          disableNetwork
        />
      </MemoryRouter>
    );

    expect(screen.getByTestId('jump-back-btn')).toBeDisabled();
    expect(screen.getByTestId('next-stanza-preview')).toHaveTextContent('Graciously accord O Lord...');

    // Jump 1: Cross-Reference to Psalm 150
    fireEvent.click(screen.getByTestId('crossref-btn-sec-psalm-150'));
    await waitFor(() => expect(navSpy).toHaveBeenCalledWith('euch-psalm150-01'));
    expect(screen.getByTestId('jump-back-btn')).toHaveTextContent('↩ Return (1)');

    // Simulate SignalR updating current chunk to Psalm 150
    rerender(
      <MemoryRouter>
        <AdminPage
          initialAuth={activeAuth}
          initialLiveState={makeLiveState('euch-psalm150-01', 2)}
          initialQuickPins={samplePins}
          initialViewMode="full"
          disableNetwork
        />
      </MemoryRouter>
    );

    // Jump 2: Quick-Pin to Prayer of Thanksgiving
    fireEvent.click(screen.getByTestId('quick-pin-sec-thanksgiving'));
    await waitFor(() => expect(navSpy).toHaveBeenCalledWith('euch-thanks-01'));
    expect(screen.getByTestId('jump-back-btn')).toHaveTextContent('↩ Return (2)');

    // Return #1 -> back to Psalm 150
    fireEvent.click(screen.getByTestId('jump-back-btn'));
    await waitFor(() => expect(navSpy).toHaveBeenLastCalledWith('euch-psalm150-01'));
    expect(screen.getByTestId('jump-back-btn')).toHaveTextContent('↩ Return (1)');

    // Return #2 -> back to original Liturgy stanza
    fireEvent.click(screen.getByTestId('jump-back-btn'));
    await waitFor(() => expect(navSpy).toHaveBeenLastCalledWith('euch-basil-fathers-01'));
    expect(screen.getByTestId('jump-back-btn')).toBeDisabled();
  });

  it('toggles Standby, Theme, and dynamic seasonal phrase override', async () => {
    const modeSpy = vi.spyOn(adminApi, 'setMode').mockResolvedValue(makeLiveState('c-1', 2, { mode: 'Standby' }));
    const themeSpy = vi.spyOn(adminApi, 'setTheme').mockResolvedValue(makeLiveState('c-1', 3, { theme: 'warm-light' }));
    const varSpy = vi.spyOn(adminApi, 'setVariableOverrides').mockResolvedValue(makeLiveState('c-1', 4));

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={activeAuth}
          initialLiveState={makeLiveState('c-1', 1)}
          initialQuickPins={samplePins}
          initialViewMode="full"
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.click(screen.getByTestId('toggle-standby-btn'));
    await waitFor(() => expect(modeSpy).toHaveBeenCalledWith('Standby'));

    fireEvent.click(screen.getByTestId('toggle-theme-btn'));
    await waitFor(() => expect(themeSpy).toHaveBeenCalledWith('warm-light'));

    // Open dynamic token popover and override ChristAction -> christ-risen
    fireEvent.click(screen.getByTestId('token-chip-ChristAction'));
    expect(screen.getByTestId('token-popover-ChristAction')).toBeInTheDocument();
    fireEvent.click(screen.getByTestId('token-opt-christ-risen'));

    await waitFor(() => expect(varSpy).toHaveBeenCalledWith({ ChristAction: 'christ-risen' }));
  });
});
