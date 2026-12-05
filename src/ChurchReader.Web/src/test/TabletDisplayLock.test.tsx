import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { vi } from 'vitest';
import { ReaderPage } from '../pages/ReaderPage';
import type { LiveStatePayload } from '../types/live';

function makeLiveState(mode: 'Reading' | 'Standby' = 'Reading', revision = 1): LiveStatePayload {
  return {
    revision,
    mode,
    theme: 'warm-dark',
    churchTitle: { en: 'St. Mark Coptic Orthodox Church' },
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
    sectionBreadcrumb: [{ en: 'Prayer of Thanksgiving' }],
    chunk: {
      id: 'chunk-1',
      sectionId: 'sec-1',
      canonicalOrder: 10,
      speakerRole: 'P',
      isInaudible: false,
      isSeasonal: false,
      columns: ['en'],
      blocks: [{ type: 'verse', speaker: 'P', en: 'Let us give thanks.' }],
      resolvedTokens: []
    },
    connectedReaderCount: 1,
    updatedAt: '2025-01-07T08:00:00Z'
  };
}

describe('Client Full Screen & Screen Wake Lock', () => {
  const originalWakeLock = Object.getOwnPropertyDescriptor(navigator, 'wakeLock');
  const originalRequestFullscreen = Object.getOwnPropertyDescriptor(
    document.documentElement,
    'requestFullscreen'
  );
  const originalExitFullscreen = Object.getOwnPropertyDescriptor(document, 'exitFullscreen');
  const originalFullscreenElement = Object.getOwnPropertyDescriptor(document, 'fullscreenElement');

  afterEach(() => {
    vi.restoreAllMocks();
    if (originalWakeLock) {
      Object.defineProperty(navigator, 'wakeLock', originalWakeLock);
    } else {
      delete (navigator as { wakeLock?: unknown }).wakeLock;
    }
    if (originalRequestFullscreen) {
      Object.defineProperty(document.documentElement, 'requestFullscreen', originalRequestFullscreen);
    } else {
      delete (document.documentElement as { requestFullscreen?: unknown }).requestFullscreen;
    }
    if (originalExitFullscreen) {
      Object.defineProperty(document, 'exitFullscreen', originalExitFullscreen);
    } else {
      delete (document as { exitFullscreen?: unknown }).exitFullscreen;
    }
    if (originalFullscreenElement) {
      Object.defineProperty(document, 'fullscreenElement', originalFullscreenElement);
    } else {
      delete (document as { fullscreenElement?: unknown }).fullscreenElement;
    }
  });

  it('acquires native Screen Wake Lock on mount, re-acquires on visibilitychange, and releases on unmount', async () => {
    const releaseListeners: Array<() => void> = [];
    const releaseMock = vi.fn().mockResolvedValue(undefined);
    const requestMock = vi.fn().mockImplementation(async () => ({
      released: false,
      release: releaseMock,
      addEventListener: (_type: string, fn: () => void) => releaseListeners.push(fn)
    }));

    Object.defineProperty(navigator, 'wakeLock', {
      configurable: true,
      value: { request: requestMock }
    });

    const { unmount } = render(<ReaderPage initialState={makeLiveState()} disableNetwork />);

    await waitFor(() => {
      expect(requestMock).toHaveBeenCalledWith('screen');
      expect(screen.getByTestId('reader-root')).toHaveAttribute('data-wakelock', 'native');
    });

    // Simulate OS releasing wake lock when tab hides, then tab returning visible
    act(() => {
      releaseListeners.forEach((fn) => fn());
      document.dispatchEvent(new Event('visibilitychange'));
    });

    await waitFor(() => {
      expect(requestMock).toHaveBeenCalledTimes(2);
    });

    unmount();
    expect(releaseMock).toHaveBeenCalled();
  });

  it('falls back to silent inline canvas video keep-awake over plain HTTP when navigator.wakeLock is unavailable', async () => {
    delete (navigator as { wakeLock?: unknown }).wakeLock;

    const stopTrack = vi.fn();
    const fakeStream = { getTracks: () => [{ stop: stopTrack }] } as unknown as MediaStream;
    const captureSpy = vi.fn().mockReturnValue(fakeStream);
    const playSpy = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
    const pauseSpy = vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});

    const origCreateElement = document.createElement.bind(document);
    vi.spyOn(document, 'createElement').mockImplementation(((tagName: string) => {
      const el = origCreateElement(tagName);
      if (tagName.toLowerCase() === 'canvas') {
        (el as unknown as { captureStream: () => MediaStream }).captureStream = captureSpy;
        (el as unknown as { getContext: () => unknown }).getContext = () => ({
          fillStyle: '',
          fillRect: vi.fn()
        });
      }
      return el;
    }) as typeof document.createElement);

    const { unmount } = render(<ReaderPage initialState={makeLiveState()} disableNetwork />);

    await waitFor(() => {
      expect(playSpy).toHaveBeenCalled();
      expect(screen.getByTestId('reader-root')).toHaveAttribute('data-wakelock', 'video-fallback');
    });

    unmount();
    expect(pauseSpy).toHaveBeenCalled();
    expect(stopTrack).toHaveBeenCalled();
  });

  it('enters and exits browser Full Screen when Full Screen button is tapped (Reading and Standby)', async () => {
    let fsEl: Element | null = null;
    const requestFullscreen = vi.fn().mockImplementation(async () => {
      fsEl = document.documentElement;
      document.dispatchEvent(new Event('fullscreenchange'));
    });
    const exitFullscreen = vi.fn().mockImplementation(async () => {
      fsEl = null;
      document.dispatchEvent(new Event('fullscreenchange'));
    });

    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      get: () => fsEl
    });
    Object.defineProperty(document.documentElement, 'requestFullscreen', {
      configurable: true,
      value: requestFullscreen
    });
    Object.defineProperty(document, 'exitFullscreen', {
      configurable: true,
      value: exitFullscreen
    });

    const { rerender } = render(<ReaderPage initialState={makeLiveState('Standby')} disableNetwork />);

    // Full Screen button is available even in Standby mode
    const btn = screen.getByTestId('fullscreen-toggle');
    expect(btn).toHaveTextContent('Full Screen');

    fireEvent.click(btn);
    await waitFor(() => {
      expect(requestFullscreen).toHaveBeenCalledWith({ navigationUI: 'hide' });
      expect(screen.getByTestId('reader-root')).toHaveAttribute('data-fullscreen', 'true');
    });

    // Switch to Reading mode while fullscreen -> compact exit button present
    rerender(<ReaderPage initialState={makeLiveState('Reading', 2)} disableNetwork />);
    const exitBtn = screen.getByTestId('fullscreen-toggle');
    expect(exitBtn).toHaveAttribute('aria-label', 'Exit full screen');

    fireEvent.click(exitBtn);
    await waitFor(() => {
      expect(exitFullscreen).toHaveBeenCalled();
      expect(screen.getByTestId('reader-root')).toHaveAttribute('data-fullscreen', 'false');
    });
  });
});
