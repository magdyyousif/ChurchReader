import { render, screen } from '@testing-library/react';
import { ReaderPage } from '../pages/ReaderPage';
import type { LiveStatePayload } from '../types/live';

function createState(overrides: Partial<LiveStatePayload> = {}): LiveStatePayload {
  return {
    revision: 1,
    mode: 'Reading',
    theme: 'warm-dark',
    churchTitle: {
      en: 'Coptic Orthodox Church',
      cop: 'Ϯⲉⲕⲕⲗⲏⲥⲓⲁ ⲛ̀ⲟⲣⲑⲟⲇⲟⲝⲟⲥ',
      ar: 'الكنيسة القبطية الأرثوذكسية'
    },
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
    sectionBreadcrumb: [{ en: 'Prayer of Thanksgiving' }],
    chunk: {
      id: 'c-1',
      sectionId: 'sec-1',
      canonicalOrder: 10,
      speakerRole: 'P',
      isInaudible: false,
      isSeasonal: false,
      columns: ['en'],
      blocks: [{ type: 'verse', speaker: 'P', en: 'Let us give thanks' }],
      resolvedTokens: []
    },
    connectedReaderCount: 1,
    updatedAt: '2025-01-07T08:00:00Z',
    ...overrides
  };
}

describe('Global Themes and Standby / Sermon Mode', () => {
  beforeEach(() => {
    let meta = document.querySelector<HTMLMetaElement>('meta[name="theme-color"]');
    if (!meta) {
      meta = document.createElement('meta');
      meta.name = 'theme-color';
      document.head.appendChild(meta);
    }
    meta.content = '#14110f';
  });

  it('defaults to warm-dark and switches cleanly to warm-light with matching theme-color meta', () => {
    const { rerender } = render(<ReaderPage initialState={createState()} disableNetwork />);

    expect(screen.getByTestId('reader-root')).toHaveAttribute('data-theme', 'warm-dark');
    expect(document.querySelector<HTMLMetaElement>('meta[name="theme-color"]')?.content).toBe('#14110f');

    rerender(<ReaderPage initialState={createState({ revision: 2, theme: 'warm-light' })} disableNetwork />);

    expect(screen.getByTestId('reader-root')).toHaveAttribute('data-theme', 'warm-light');
    expect(document.documentElement.dataset.theme).toBe('warm-light');
    expect(document.querySelector<HTMLMetaElement>('meta[name="theme-color"]')?.content).toBe('#f6efe2');
  });

  it('transitions smoothly to Standby / Sermon screen and resumes Reading cleanly', () => {
    const { rerender } = render(
      <ReaderPage initialState={createState({ revision: 1, mode: 'Standby' })} disableNetwork />
    );

    expect(screen.getByTestId('standby-screen')).toBeInTheDocument();
    expect(screen.getByText('Coptic Orthodox Church')).toBeInTheDocument();
    expect(screen.getByText('الكنيسة القبطية الأرثوذكسية')).toBeInTheDocument();
    expect(screen.getByTestId('standby-coptic-date')).toHaveTextContent('29 Kiahk 1741 · Feast of the Nativity');
    expect(screen.queryByTestId('stanza-view')).not.toBeInTheDocument();
    expect(screen.queryByTestId('font-increase')).not.toBeInTheDocument();
    expect(document.querySelector<HTMLMetaElement>('meta[name="theme-color"]')?.content).toBe('#0d0b0a');

    // Resume live reading
    rerender(<ReaderPage initialState={createState({ revision: 2, mode: 'Reading' })} disableNetwork />);
    expect(screen.queryByTestId('standby-screen')).not.toBeInTheDocument();
    expect(screen.getByTestId('stanza-view')).toBeInTheDocument();
  });
});
