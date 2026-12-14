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

  it('keeps section commentary hidden by default, opens a collapsible dialog on tap, and keeps following live admin updates (CR-44)', () => {
    const s1 = makeState({
      revision: 1,
      activeSectionCommentary: {
        sectionId: 'sec-thanksgiving',
        sectionTitleEn: 'Prayer of Thanksgiving',
        sectionTitleAr: 'صلاة الشكر',
        textEn: 'St. Paul exhorts us to give thanks in everything (1 Thess 5:18).',
        textAr: 'يحثنا القديس بولس أن نشكر في كل شيء.'
      }
    });

    const { rerender } = render(<ReaderPage initialState={s1} disableNetwork />);

    // Hidden by default: dialog is not open, only the discreet Commentary launcher button appears
    expect(screen.queryByTestId('reader-commentary-dialog')).not.toBeInTheDocument();
    const openBtn = screen.getByTestId('reader-commentary-open-btn');
    expect(openBtn).toHaveTextContent('Commentary');

    // Individual taps to open collapsible commentary dialog
    fireEvent.click(openBtn);
    expect(screen.getByTestId('reader-commentary-dialog')).toBeInTheDocument();
    expect(screen.getByTestId('reader-commentary-body')).toHaveTextContent('St. Paul exhorts us');
    expect(screen.getByTestId('reader-commentary-body')).toHaveTextContent('يحثنا القديس بولس');

    // Collapse & expand cleanly
    fireEvent.click(screen.getByTestId('reader-commentary-toggle-btn'));
    expect(screen.queryByTestId('reader-commentary-body')).not.toBeInTheDocument();
    fireEvent.click(screen.getByTestId('reader-commentary-toggle-btn'));
    expect(screen.getByTestId('reader-commentary-body')).toBeInTheDocument();

    // Admin advances live screen to a new section with different commentary -> prayer AND dialog both follow live!
    const s2 = makeState({
      revision: 2,
      sectionBreadcrumb: [{ en: 'Liturgy of Saint Basil' }, { en: 'Orthodox Creed' }],
      chunk: {
        ...s1.chunk!,
        id: 'creed-01',
        sectionId: 'sec-creed',
        blocks: [{ type: 'verse', speaker: 'C', en: 'Truly we believe in one God.' }]
      },
      activeSectionCommentary: {
        sectionId: 'sec-creed',
        sectionTitleEn: 'Orthodox Creed',
        textEn: 'Formulated at Nicaea (325 AD) and Constantinople (381 AD).'
      }
    });
    rerender(<ReaderPage initialState={s2} disableNetwork />);
    expect(screen.getByText('Truly we believe in one God.')).toBeInTheDocument();
    expect(screen.getByTestId('reader-commentary-body')).toHaveTextContent('Formulated at Nicaea');

    // Admin advances to a section without commentary -> prayer keeps following live & dialog shows unobtrusive collapsed notice
    const s3 = makeState({
      revision: 3,
      chunk: {
        ...s1.chunk!,
        id: 'litany-01',
        sectionId: 'sec-litany',
        blocks: [{ type: 'verse', speaker: 'P', en: 'Pray for the peace of the Church.' }]
      },
      activeSectionCommentary: null
    });
    rerender(<ReaderPage initialState={s3} disableNetwork />);
    expect(screen.getByText('Pray for the peace of the Church.')).toBeInTheDocument();
    expect(screen.queryByTestId('reader-commentary-body')).not.toBeInTheDocument();
    expect(screen.getByTestId('reader-commentary-dialog')).toHaveTextContent('No commentary for this section');

    // Close dialog cleanly
    fireEvent.click(screen.getByTestId('reader-commentary-close-btn'));
    expect(screen.queryByTestId('reader-commentary-dialog')).not.toBeInTheDocument();
  });
});
