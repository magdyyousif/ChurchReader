import { useEffect, useState } from 'react';
import type { BookSummary, DailyReadingItem, EvaluatedBookToc } from '../api/adminApi';
import { TocAndSearchPanel } from './TocAndSearchPanel';

interface QuickTocDrawerProps {
  isOpen: boolean;
  onClose: () => void;
  activeBookId?: string | null;
  activeBookTitle?: string | null;
  activeChunkId?: string | null;
  copticDateOverride?: string | null;
  seasonOverride?: string | null;
  dayOfWeekOverride?: string | null;
  useVespersNextDay: boolean;
  showInstructions?: boolean;
  canControl: boolean;
  busy: boolean;
  onSelectChunk: (chunkId: string) => void;
  onStartBookFlow?: (bookId: string) => void;
  initialBooks?: BookSummary[];
  initialToc?: EvaluatedBookToc | null;
  initialReadings?: DailyReadingItem[];
  disableNetwork?: boolean;
}

export function QuickTocDrawer({
  isOpen,
  onClose,
  activeBookId,
  activeBookTitle,
  activeChunkId,
  copticDateOverride,
  seasonOverride,
  dayOfWeekOverride,
  useVespersNextDay,
  showInstructions = false,
  canControl,
  busy,
  onSelectChunk,
  onStartBookFlow,
  initialBooks,
  initialToc,
  initialReadings,
  disableNetwork = false
}: QuickTocDrawerProps) {
  const [tab, setTab] = useState<'toc' | 'search'>('toc');

  useEffect(() => {
    if (!isOpen) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        onClose();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [isOpen, onClose]);

  if (!isOpen) return null;

  return (
    <div className="cr-toc-drawer-layer" data-testid="quick-toc-drawer-layer">
      <div
        className="cr-toc-drawer-backdrop"
        onClick={onClose}
        aria-hidden="true"
        data-testid="quick-toc-backdrop"
      />
      <div
        className="cr-toc-drawer"
        role="dialog"
        aria-modal="true"
        aria-label={activeBookTitle ? `Table of contents: ${activeBookTitle}` : 'Book Table of Contents'}
        data-testid="quick-toc-drawer"
      >
        <div className="cr-toc-drawer-header">
          <div className="cr-toc-drawer-title-group">
            <span className="cr-eyebrow">Quick Book Navigation</span>
            <h2 className="cr-toc-drawer-title">{activeBookTitle || 'Table of Contents'}</h2>
          </div>
          <button
            type="button"
            className="cr-btn cr-toc-drawer-close"
            onClick={onClose}
            aria-label="Close Table of Contents"
            data-testid="quick-toc-close-btn"
          >
            ✕ Close
          </button>
        </div>

        <div className="cr-toc-drawer-content">
          <TocAndSearchPanel
            activeTab={tab}
            onTabChange={setTab}
            activeBookId={activeBookId}
            activeChunkId={activeChunkId}
            copticDateOverride={copticDateOverride}
            seasonOverride={seasonOverride}
            dayOfWeekOverride={dayOfWeekOverride}
            useVespersNextDay={useVespersNextDay}
            showInstructions={showInstructions}
            canControl={canControl}
            busy={busy}
            onSelectChunk={(chunkId) => {
              onSelectChunk(chunkId);
              onClose();
            }}
            onStartBookFlow={
              onStartBookFlow
                ? (bookId) => {
                    onStartBookFlow(bookId);
                    onClose();
                  }
                : undefined
            }
            initialBooks={initialBooks}
            initialToc={initialToc}
            initialReadings={initialReadings}
            disableNetwork={disableNetwork}
          />
        </div>
      </div>
    </div>
  );
}
