import { useEffect, useRef, useState } from 'react';
import { StandbyScreen } from '../components/StandbyScreen';
import { StanzaView } from '../components/StanzaView';
import { useLiveReader } from '../hooks/useLiveReader';
import { useTabletDisplayLock } from '../hooks/useTabletDisplayLock';
import type { LiveStatePayload } from '../types/live';

const FONT_SCALE_STORAGE_KEY = 'churchreader:fontScale';
const MIN_SCALE = 0.8;
const MAX_SCALE = 2.2;
const STEP_SCALE = 0.1;

function loadSavedFontScale(): number {
  try {
    const raw = window.localStorage.getItem(FONT_SCALE_STORAGE_KEY);
    if (!raw) return 1.0;
    const parsed = Number.parseFloat(raw);
    if (Number.isNaN(parsed)) return 1.0;
    return clampScale(parsed);
  } catch {
    return 1.0;
  }
}

function clampScale(value: number): number {
  const rounded = Math.round(value * 10) / 10;
  return Math.min(MAX_SCALE, Math.max(MIN_SCALE, rounded));
}

interface ReaderPageProps {
  initialState?: LiveStatePayload | null;
  disableNetwork?: boolean;
}

export function ReaderPage({ initialState = null, disableNetwork = false }: ReaderPageProps) {
  const { state, status } = useLiveReader({
    role: 'reader',
    initialState,
    disableNetwork
  });

  const {
    isFullscreen,
    isStandalonePwa,
    canFullscreen,
    wakeLockMode,
    toggleFullscreen
  } = useTabletDisplayLock();

  const [fontScale, setFontScale] = useState<number>(() => loadSavedFontScale());
  const scrollRef = useRef<HTMLDivElement | null>(null);
  const activeChunkId = state?.chunk?.id ?? null;

  useEffect(() => {
    try {
      window.localStorage.setItem(FONT_SCALE_STORAGE_KEY, fontScale.toFixed(1));
    } catch {
      // Ignore storage quota / privacy errors
    }
  }, [fontScale]);

  // Reset vertical scroll smoothly to top whenever the active chunk changes
  useEffect(() => {
    if (scrollRef.current) {
      scrollRef.current.scrollTop = 0;
    }
  }, [activeChunkId]);

  const theme = state?.theme === 'warm-light' ? 'warm-light' : 'warm-dark';
  const isStandby = state?.mode === 'Standby';
  const isOffline = status === 'reconnecting' || status === 'disconnected';

  // Sync document theme attribute and browser status bar theme-color for Android PWA
  useEffect(() => {
    document.documentElement.dataset.theme = theme;
    const meta = document.querySelector<HTMLMetaElement>('meta[name="theme-color"]');
    if (meta) {
      meta.content = isStandby ? '#0d0b0a' : theme === 'warm-light' ? '#f6efe2' : '#14110f';
    }
  }, [theme, isStandby]);

  const breadcrumbText = state
    ? [state.bookTitle?.en, ...state.sectionBreadcrumb.map((s) => s.en)].filter(Boolean).join(' · ')
    : '';

  const decreaseFont = () => setFontScale((prev) => clampScale(prev - STEP_SCALE));
  const increaseFont = () => setFontScale((prev) => clampScale(prev + STEP_SCALE));

  const showFullscreenButton = canFullscreen && !isStandalonePwa;

  return (
    <div
      className="cr-reader-root"
      data-theme={theme}
      data-mode={isStandby ? 'standby' : 'reading'}
      data-fullscreen={isFullscreen ? 'true' : 'false'}
      data-wakelock={wakeLockMode}
      data-testid="reader-root"
      style={{ '--cr-font-scale': fontScale } as React.CSSProperties}
    >
      {isOffline && (
        <span
          className="cr-connection-dot"
          data-testid="connection-offline-dot"
          role="status"
          aria-label="Reconnecting to church server"
          title="Reconnecting to church server"
        />
      )}

      {isStandby ? (
        <>
          <StandbyScreen churchTitle={state?.churchTitle} liturgicalDay={state?.liturgicalDay} />
          {showFullscreenButton && !isFullscreen && (
            <div className="cr-font-controls cr-font-controls-visible" role="group" aria-label="Display controls">
              <button
                type="button"
                className="cr-font-btn cr-fullscreen-btn"
                onClick={() => void toggleFullscreen()}
                aria-label="Enter full screen and keep screen awake"
                data-testid="fullscreen-toggle"
              >
                ⛶ Full Screen
              </button>
            </div>
          )}
        </>
      ) : (
        <>
          <header className="cr-reader-header" aria-label="Current prayer location">
            <span className="cr-reader-breadcrumb" data-testid="reader-breadcrumb">
              {breadcrumbText || 'ChurchReader'}
            </span>
          </header>

          <main
            ref={scrollRef}
            className="cr-reader-stage"
            data-testid="reader-stage"
          >
            {state?.chunk ? (
              <StanzaView chunk={state.chunk} hideInstructions={!Boolean(state.showInstructions)} />
            ) : (
              <div className="cr-reader-waiting" data-testid="reader-waiting">
                <img src="/icons/church-cross.svg" alt="" className="cr-waiting-icon" />
                <p>Waiting for the service leader to select a prayer…</p>
              </div>
            )}
          </main>

          <div
            className={`cr-font-controls${showFullscreenButton && !isFullscreen ? ' cr-font-controls-visible' : ''}`}
            role="group"
            aria-label="Display and text size controls"
          >
            {showFullscreenButton && (
              <button
                type="button"
                className={`cr-font-btn${!isFullscreen ? ' cr-fullscreen-btn' : ''}`}
                onClick={() => void toggleFullscreen()}
                aria-label={isFullscreen ? 'Exit full screen' : 'Enter full screen and keep screen awake'}
                title={isFullscreen ? 'Exit full screen' : 'Full screen & keep screen awake'}
                data-testid="fullscreen-toggle"
              >
                {isFullscreen ? '⤢' : '⛶ Full Screen'}
              </button>
            )}
            <button
              type="button"
              className="cr-font-btn"
              onClick={decreaseFont}
              disabled={fontScale <= MIN_SCALE}
              aria-label="Decrease text size"
              data-testid="font-decrease"
            >
              A−
            </button>
            <button
              type="button"
              className="cr-font-btn"
              onClick={increaseFont}
              disabled={fontScale >= MAX_SCALE}
              aria-label="Increase text size"
              data-testid="font-increase"
            >
              A+
            </button>
          </div>
        </>
      )}
    </div>
  );
}
