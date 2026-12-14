import { useEffect } from 'react';
import type { AuthStatusResponse } from '../api/adminApi';
import type { ConnectionStatus } from '../hooks/useLiveReader';
import type { LiveStatePayload } from '../types/live';
import { FIT_MODE_OPTIONS, type DynamicFitMode } from '../utils/dynamicPaginator';
import { StanzaView } from './StanzaView';

interface AdminFocusViewProps {
  auth: AuthStatusResponse;
  state: LiveStatePayload | null;
  readerCount: number;
  connectionStatus: ConnectionStatus;
  canControl: boolean;
  busy: boolean;
  notice: string | null;
  onDismissNotice: () => void;
  onPrev: () => void;
  onNext: () => void;
  canGoPrev?: boolean;
  canGoNext?: boolean;
  onPrevSection?: () => void;
  onNextSection?: () => void;
  fitMode?: DynamicFitMode;
  onChangeFitMode?: (mode: DynamicFitMode) => void;
  onTakeOver: () => void;
  onOpenToc?: () => void;
  onOpenFullView: () => void;
  onSelectDayOfWeek?: (dayOfWeek: string | null) => void;
  jumpBackCount?: number;
  onReturn?: () => void;
  onJumpToSection?: (sectionId: string) => void;
}

const FOCUS_DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

export function AdminFocusView({
  auth,
  state,
  readerCount,
  connectionStatus,
  canControl,
  busy,
  notice,
  onDismissNotice,
  onPrev,
  onNext,
  canGoPrev,
  canGoNext,
  onPrevSection,
  onNextSection,
  fitMode,
  onChangeFitMode,
  onTakeOver,
  onOpenToc,
  onOpenFullView,
  onSelectDayOfWeek,
  jumpBackCount = 0,
  onReturn,
  onJumpToSection
}: AdminFocusViewProps) {
  const isActive = auth.isActiveController;
  const isStandby = state?.mode === 'Standby';
  const showInstructions = Boolean(state?.showInstructions);
  const effectiveCanPrev = canGoPrev ?? Boolean(state?.prevChunkId);
  const effectiveCanNext = canGoNext ?? Boolean(state?.nextChunkId);
  const chunk = state?.chunk ?? null;
  const breadcrumb = state
    ? [state.bookTitle?.en, ...state.sectionBreadcrumb.map((s) => s.en)].filter(Boolean).join(' · ')
    : '';
  const seasonLabel = state?.liturgicalDay
    ? `${state.liturgicalDay.dayOfWeek} · ${state.liturgicalDay.copticDate.day} ${state.liturgicalDay.copticDate.monthNameEn} · ${state.liturgicalDay.specialDayName || state.liturgicalDay.primarySeason}`
    : null;
  const showQuickDow = Boolean(onSelectDayOfWeek) && (state?.bookId === 'kiahk-psalmody' || Boolean(state?.dayOfWeekOverride));

  const crossRefLinks = (() => {
    const resolvedById = new Map((state?.crossRefs ?? []).map((r) => [r.sectionId, r]));
    const ids = new Set<string>();
    if (chunk?.crossRefSectionId) ids.add(chunk.crossRefSectionId);
    for (const blk of chunk?.blocks ?? []) {
      if (blk.crossRefSectionId) ids.add(blk.crossRefSectionId);
    }
    for (const r of state?.crossRefs ?? []) {
      ids.add(r.sectionId);
    }
    return [...ids].map((secId) => {
      const info = resolvedById.get(secId);
      const label = info
        ? info.bookId !== state?.bookId
          ? `${info.bookTitleEn} · ${info.sectionTitleEn}`
          : info.sectionTitleEn
        : secId;
      return { sectionId: secId, label };
    });
  })();

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (!canControl || busy) return;
      const target = e.target as HTMLElement | null;
      if (target && ['INPUT', 'TEXTAREA', 'SELECT', 'BUTTON'].includes(target.tagName)) {
        return;
      }
      if (e.shiftKey && e.key === 'ArrowRight') {
        if (onNextSection && state?.nextSectionFirstChunkId) {
          e.preventDefault();
          onNextSection();
        }
      } else if (e.shiftKey && e.key === 'ArrowLeft') {
        if (onPrevSection && state?.prevSectionFirstChunkId) {
          e.preventDefault();
          onPrevSection();
        }
      } else if (e.key === 'ArrowRight' || e.key === 'PageDown' || e.key === ' ') {
        if (effectiveCanNext) {
          e.preventDefault();
          onNext();
        }
      } else if (e.key === 'ArrowLeft' || e.key === 'PageUp') {
        if (effectiveCanPrev) {
          e.preventDefault();
          onPrev();
        }
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [
    canControl,
    busy,
    effectiveCanNext,
    effectiveCanPrev,
    state?.nextSectionFirstChunkId,
    state?.prevSectionFirstChunkId,
    onNext,
    onPrev,
    onNextSection,
    onPrevSection
  ]);

  return (
    <div className="cr-focus-root" data-testid="admin-workspace" data-view="focus">
      <header className="cr-focus-header" data-testid="admin-focus-header">
        <div className="cr-focus-header-left">
          <span className="cr-status-pill" data-testid="controller-mode-pill">
            {isActive ? '● Active Controller' : '○ Observe Mode'}
          </span>
          <span className="cr-focus-who" data-testid="active-controller-name">
            {isActive
              ? `You (${auth.controllerName})`
              : auth.activeControllerName
                ? `Controlled by: ${auth.activeControllerName}`
                : 'No active controller'}
          </span>
          <span className="cr-tablet-count" data-testid="tablet-count">
            {readerCount} {readerCount === 1 ? 'tablet' : 'tablets'}
          </span>
          {seasonLabel && (
            <span className="cr-cal-pill cr-cal-season" data-testid="focus-season-pill">
              {seasonLabel}
            </span>
          )}
          {connectionStatus !== 'connected' && (
            <span className="cr-conn-warn" title="SignalR connection status">
              {connectionStatus}
            </span>
          )}
        </div>

        <div className="cr-focus-header-right">
          {jumpBackCount > 0 && onReturn && (
            <button
              type="button"
              className="cr-btn cr-btn-sm cr-btn-return"
              disabled={!canControl || busy}
              onClick={onReturn}
              data-testid="focus-return-btn"
            >
              ↩ Return ({jumpBackCount})
            </button>
          )}
          {fitMode && onChangeFitMode && (
            <select
              className="cr-season-select"
              value={fitMode}
              disabled={busy}
              onChange={(e) => onChangeFitMode(e.target.value as DynamicFitMode)}
              aria-label="Screen fit pagination mode"
              data-testid="fit-mode-select"
            >
              {FIT_MODE_OPTIONS.map((opt) => (
                <option key={opt.id} value={opt.id}>
                  {opt.label}
                </option>
              ))}
            </select>
          )}
          {showQuickDow && onSelectDayOfWeek && (
            <select
              className="cr-season-select"
              value={state?.dayOfWeekOverride ?? ''}
              disabled={!canControl || busy}
              onChange={(e) => onSelectDayOfWeek(e.target.value || null)}
              aria-label="Day of Week"
              data-testid="focus-dow-select"
            >
              <option value="">Day: Auto ({state?.liturgicalDay.dayOfWeek})</option>
              {FOCUS_DAYS.map((d) => (
                <option key={d} value={d}>
                  {d}
                </option>
              ))}
            </select>
          )}
          {!isActive && (
            <button
              type="button"
              className="cr-btn cr-btn-warning"
              onClick={onTakeOver}
              disabled={busy}
              data-testid="take-over-btn"
            >
              Take Over Control
            </button>
          )}
          {onOpenToc && (
            <button
              type="button"
              className="cr-btn cr-btn-sm cr-btn-toc-quick"
              onClick={onOpenToc}
              title={state?.bookTitle?.en ? `Open Table of Contents for ${state.bookTitle.en}` : 'Open Book Table of Contents'}
              data-testid="focus-open-toc-btn"
            >
              📖 Book TOC
            </button>
          )}
          <button
            type="button"
            className="cr-btn cr-btn-sm"
            onClick={onOpenFullView}
            data-testid="open-full-view-btn"
          >
            ☰ Full View
          </button>
        </div>
      </header>

      {notice && (
        <div className="cr-admin-notice" role="status" data-testid="admin-notice">
          <span>{notice}</span>
          <button type="button" className="cr-btn-link" onClick={onDismissNotice}>
            Dismiss
          </button>
        </div>
      )}

      {!canControl && (
        <div className="cr-observe-callout cr-focus-observe" data-testid="observe-mode-callout">
          Observe Mode — <strong>{auth.activeControllerName || 'another admin'}</strong> is leading. Tap{' '}
          <strong>Take Over Control</strong> above to use Back / Next.
        </div>
      )}

      <main className="cr-focus-stage" aria-label="Currently live prayer">
        <div className="cr-focus-meta">
          <div className="cr-focus-meta-left">
            <span className="cr-eyebrow">
              {isStandby ? 'Tablets in Standby' : 'Live On Tablets'}
              {state?.activePlaylistName ? ` · 🎵 ${state.activePlaylistName}` : ''}
              {state?.activeWindow
                ? ` · Page ${state.activeWindow.pageIndex + 1} / ${state.activeWindow.totalPages}`
                : state?.flowPosition && state?.flowTotal
                  ? ` · Slide ${state.flowPosition} / ${state.flowTotal}`
                  : ''}
            </span>
            {breadcrumb && <div className="cr-deck-breadcrumb">{breadcrumb}</div>}
          </div>
          {chunk?.label && <span className="cr-chunk-label-pill">{chunk.label}</span>}
        </div>

        <div className="cr-focus-preview-scroll">
          {chunk ? (
            !showInstructions &&
            chunk.blocks.length > 0 &&
            chunk.blocks.every((b) => b.type === 'rubric' || b.type === 'cross_ref') ? (
              <p className="cr-muted" data-testid="hidden-instruction-notice">
                Instructions are hidden on tablets. Press <strong>Next →</strong> to continue.
              </p>
            ) : (
              <StanzaView chunk={chunk} compact hideInstructions={!showInstructions} />
            )
          ) : (
            <p className="cr-muted">
              No prayer selected yet. Tap <strong>Full View</strong> to choose a book, playlist, or section.
            </p>
          )}

          {crossRefLinks.length > 0 && onJumpToSection && (
            <div className="cr-cross-refs" data-testid="focus-cross-refs-bar">
              {crossRefLinks.map((link) => (
                <button
                  key={link.sectionId}
                  type="button"
                  className="cr-btn cr-btn-crossref"
                  disabled={!canControl || busy}
                  onClick={() => onJumpToSection(link.sectionId)}
                  data-testid={`focus-crossref-btn-${link.sectionId}`}
                >
                  ↗ {link.label}
                </button>
              ))}
            </div>
          )}
        </div>

        <div className="cr-focus-upnext" data-testid="focus-upnext">
          <span className="cr-eyebrow">Up Next:</span>{' '}
          {state?.nextChunkPreview ? (
            <span>
              <strong>{state.nextChunkPreview.sectionTitleEn}</strong>
              {state.nextChunkPreview.firstLineEn ? ` — ${state.nextChunkPreview.firstLineEn}` : ''}
            </span>
          ) : (
            <span className="cr-muted">End of current flow</span>
          )}
        </div>
      </main>

      <footer className="cr-focus-controls" aria-label="Slide navigation controls">
        {onPrevSection && (
          <button
            type="button"
            className="cr-btn cr-focus-sec-btn"
            disabled={!canControl || !state?.prevSectionFirstChunkId || busy}
            onClick={onPrevSection}
            title="Jump to start of previous section (Shift + ←)"
            aria-label="Previous Section"
            data-testid="nav-prev-section-btn"
          >
            ⏮ Prev Section
          </button>
        )}
        <button
          type="button"
          className="cr-btn cr-focus-nav-btn"
          disabled={!canControl || !effectiveCanPrev || busy}
          onClick={onPrev}
          data-testid="nav-prev-btn"
        >
          ← Back
        </button>
        <button
          type="button"
          className="cr-btn cr-focus-nav-btn cr-btn-primary"
          disabled={!canControl || !effectiveCanNext || busy}
          onClick={onNext}
          data-testid="nav-next-btn"
        >
          Next →
        </button>
        {onNextSection && (
          <button
            type="button"
            className="cr-btn cr-focus-sec-btn"
            disabled={!canControl || !state?.nextSectionFirstChunkId || busy}
            onClick={onNextSection}
            title={
              state?.nextSectionTitleEn
                ? `Skip entire section → ${state.nextSectionTitleEn} (Shift + →)`
                : 'Skip current section (Shift + →)'
            }
            aria-label="Skip Section"
            data-testid="nav-next-section-btn"
          >
            Skip Section ⏭
          </button>
        )}
      </footer>
    </div>
  );
}
