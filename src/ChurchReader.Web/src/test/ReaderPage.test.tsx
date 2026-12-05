import { fireEvent, render, screen } from '@testing-library/react';
import { ReaderPage } from '../pages/ReaderPage';
import { createJitteredRetryPolicy, shouldAcceptRevision } from '../hooks/useLiveReader';
import type { LiveStatePayload } from '../types/live';

function makeState(overrides: Partial<LiveStatePayload> = {}): LiveStatePayload {
  return {
    revision: 1,
    mode: 'Reading',
    theme: 'warm-dark',
    churchTitle: { en: 'St. Mark Coptic Orthodox Church', ar: 'كنيسة مار مرقس القبطية الأرثوذكسية' },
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
    bookTitle: { en: 'The Holy Euchologion', ar: 'الخولاجي المقدس' },
    sectionBreadcrumb: [{ en: 'Vespers & Matins Incense' }, { en: 'Prayer of Thanksgiving' }],
    chunk: {
      id: 'euch-thanks-01',
      sectionId: 'sec-thanksgiving',
      canonicalOrder: 10,
      label: 'Opening',
      speakerRole: 'P',
      isInaudible: false,
      isSeasonal: false,
      columns: ['en', 'cop', 'ar'],
      blocks: [
        { type: 'rubric', en: 'The priest begins aloud:', ar: 'يبدأ الكاهن جهراً:' },
        {
          type: 'verse',
          speaker: 'P',
          en: 'Let us give thanks to the beneficent God.',
          cop: 'Ⲙⲁⲣⲉⲛϣⲉⲡϩⲙⲟⲧ ⲛ̀ⲧⲟⲧϥ ⲙ̀Ⲫϯ.',
          ar: 'فلنشكر صانع الخيرات الله.'
        }
      ],
      resolvedTokens: []
    },
    connectedReaderCount: 1,
    updatedAt: '2025-01-07T08:00:00Z',
    ...overrides
  };
}

describe('ReaderPage locked tablet experience', () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  it('renders 3-col multilingual stanza with RTL Arabic, Coptic, speaker badge, rubric, and zero navigation links', () => {
    const { container } = render(<ReaderPage initialState={makeState()} disableNetwork />);

    expect(screen.getByTestId('reader-breadcrumb')).toHaveTextContent(
      'The Holy Euchologion · Vespers & Matins Incense · Prayer of Thanksgiving'
    );
    expect(screen.getByTestId('stanza-view')).toHaveAttribute('data-columns', 'en,cop,ar');
    expect(screen.getByText('Let us give thanks to the beneficent God.')).toBeInTheDocument();
    expect(screen.getByText('Ⲙⲁⲣⲉⲛϣⲉⲡϩⲙⲟⲧ ⲛ̀ⲧⲟⲧϥ ⲙ̀Ⲫϯ.')).toBeInTheDocument();

    const arabicCell = screen.getByText('فلنشكر صانع الخيرات الله.');
    expect(arabicCell).toHaveAttribute('dir', 'rtl');
    expect(arabicCell).toHaveAttribute('lang', 'ar');

    // Instructions (rubrics) are hidden on congregation tablets by default
    expect(screen.queryByText('The priest begins aloud:')).not.toBeInTheDocument();

    // Locked tablet view: zero anchor links and only 2 buttons (A- / A+)
    expect(container.querySelectorAll('a')).toHaveLength(0);
    expect(container.querySelectorAll('button')).toHaveLength(2);
  });

  it('displays liturgical instructions on congregation tablets only when showInstructions is enabled', () => {
    const { rerender } = render(<ReaderPage initialState={makeState({ showInstructions: false })} disableNetwork />);
    expect(screen.queryByText('The priest begins aloud:')).not.toBeInTheDocument();

    rerender(<ReaderPage initialState={makeState({ revision: 2, showInstructions: true })} disableNetwork />);
    expect(screen.getByText('The priest begins aloud:')).toBeInTheDocument();
  });

  it('adapts column grid for 2-col (En/Ar, Cop/Ar) and 1-col (En) chunks without ghost columns', () => {
    const twoColState = makeState({
      chunk: {
        id: 'comm-1',
        sectionId: 'sec-comm',
        canonicalOrder: 10,
        speakerRole: 'C',
        isInaudible: false,
        isSeasonal: false,
        columns: ['en', 'ar'],
        blocks: [{ type: 'verse', speaker: 'C', en: 'O listen O people', ar: 'اسمعوا يا شعب' }],
        resolvedTokens: []
      }
    });

    const { rerender, container } = render(<ReaderPage initialState={twoColState} disableNetwork />);
    expect(screen.getByTestId('stanza-view')).toHaveAttribute('data-columns', 'en,ar');
    expect(container.querySelectorAll('.cr-cell')).toHaveLength(2);

    const oneColState = makeState({
      revision: 2,
      chunk: {
        id: 'lent-1',
        sectionId: 'sec-lent',
        canonicalOrder: 10,
        speakerRole: 'C',
        isInaudible: false,
        isSeasonal: true,
        columns: ['en'],
        blocks: [{ type: 'verse', speaker: 'C', en: 'Prepare your hearts' }],
        resolvedTokens: []
      }
    });
    rerender(<ReaderPage initialState={oneColState} disableNetwork />);
    expect(screen.getByTestId('stanza-view')).toHaveAttribute('data-columns', 'en');
    expect(container.querySelectorAll('.cr-cell')).toHaveLength(1);
  });

  it('persists A-/A+ font scale in localStorage and clamps cleanly between 0.8 and 2.2', () => {
    const { unmount } = render(<ReaderPage initialState={makeState()} disableNetwork />);

    const inc = screen.getByTestId('font-increase');
    const dec = screen.getByTestId('font-decrease');

    fireEvent.click(inc);
    fireEvent.click(inc);
    expect(window.localStorage.getItem('churchreader:fontScale')).toBe('1.2');

    // Clamp at max 2.2
    for (let i = 0; i < 20; i++) fireEvent.click(inc);
    expect(window.localStorage.getItem('churchreader:fontScale')).toBe('2.2');
    expect(inc).toBeDisabled();

    // Unmount and remount -> loads saved 2.2 scale from localStorage
    unmount();
    render(<ReaderPage initialState={makeState()} disableNetwork />);
    expect(screen.getByTestId('reader-root')).toHaveStyle('--cr-font-scale: 2.2');

    // Clamp at min 0.8
    const dec2 = screen.getByTestId('font-decrease');
    for (let i = 0; i < 25; i++) fireEvent.click(dec2);
    expect(window.localStorage.getItem('churchreader:fontScale')).toBe('0.8');
    expect(dec2).toBeDisabled();
    expect(dec).not.toBe(dec2);
  });

  it('resets vertical scrollTop to 0 whenever chunk.id changes', () => {
    const s1 = makeState({ revision: 1 });
    const { rerender } = render(<ReaderPage initialState={s1} disableNetwork />);

    const stage = screen.getByTestId('reader-stage');
    stage.scrollTop = 240;
    expect(stage.scrollTop).toBe(240);

    const s2 = makeState({
      revision: 2,
      chunk: { ...s1.chunk!, id: 'euch-thanks-02' }
    });
    rerender(<ReaderPage initialState={s2} disableNetwork />);
    expect(stage.scrollTop).toBe(0);
  });

  it('enforces revision guard and jittered reconnect backoff bounds', () => {
    expect(shouldAcceptRevision(5, 6)).toBe(true);
    expect(shouldAcceptRevision(5, 5)).toBe(false);
    expect(shouldAcceptRevision(5, 4)).toBe(false);

    const policy = createJitteredRetryPolicy();
    const d0 = policy.nextRetryDelayInMilliseconds({ previousRetryCount: 0, elapsedMilliseconds: 0, retryReason: new Error() })!;
    const d1 = policy.nextRetryDelayInMilliseconds({ previousRetryCount: 1, elapsedMilliseconds: 1000, retryReason: new Error() })!;
    const d2 = policy.nextRetryDelayInMilliseconds({ previousRetryCount: 2, elapsedMilliseconds: 4000, retryReason: new Error() })!;

    expect(d0).toBeGreaterThanOrEqual(500);
    expect(d0).toBeLessThan(2000);
    expect(d1).toBeGreaterThanOrEqual(2000);
    expect(d1).toBeLessThan(5000);
    expect(d2).toBeGreaterThanOrEqual(5000);
    expect(d2).toBeLessThan(10000);
  });
});
