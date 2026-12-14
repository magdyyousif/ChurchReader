import { useState } from 'react';
import type { QuickPinItem } from '../api/adminApi';
import type { LiveStatePayload, ResolvedTokenInfo } from '../types/live';
import { FIT_MODE_OPTIONS, type DynamicFitMode } from '../utils/dynamicPaginator';
import { StanzaView } from './StanzaView';

interface LiveOperatingDeckProps {
  state: LiveStatePayload | null;
  canControl: boolean;
  busy: boolean;
  quickPins: QuickPinItem[];
  jumpBackCount: number;
  onPrev: () => void;
  onNext: () => void;
  canGoPrev?: boolean;
  canGoNext?: boolean;
  onPrevSection?: () => void;
  onNextSection?: () => void;
  fitMode?: DynamicFitMode;
  onChangeFitMode?: (mode: DynamicFitMode) => void;
  onReturn: () => void;
  onJumpToChunk: (chunkId: string) => void;
  onJumpToSection: (sectionId: string) => void;
  onToggleMode: () => void;
  onToggleTheme: () => void;
  onToggleSilentPrayers?: () => void;
  onToggleInstructions?: () => void;
  onOverrideVariable: (key: string, optionId: string | null) => void;
}

export function LiveOperatingDeck({
  state,
  canControl,
  busy,
  quickPins,
  jumpBackCount,
  onPrev,
  onNext,
  canGoPrev,
  canGoNext,
  onPrevSection,
  onNextSection,
  fitMode,
  onChangeFitMode,
  onReturn,
  onJumpToChunk,
  onJumpToSection,
  onToggleMode,
  onToggleTheme,
  onToggleSilentPrayers,
  onToggleInstructions,
  onOverrideVariable
}: LiveOperatingDeckProps) {
  const [openTokenKey, setOpenTokenKey] = useState<string | null>(null);

  const isStandby = state?.mode === 'Standby';
  const isWarmLight = state?.theme === 'warm-light';
  const showSilentPrayers = Boolean(state?.showSilentPrayers);
  const showInstructions = Boolean(state?.showInstructions);
  const effectiveCanPrev = canGoPrev ?? Boolean(state?.prevChunkId);
  const effectiveCanNext = canGoNext ?? Boolean(state?.nextChunkId);
  const chunk = state?.chunk ?? null;
  const breadcrumb = state
    ? [state.bookTitle?.en, ...state.sectionBreadcrumb.map((s) => s.en)].filter(Boolean).join(' · ')
    : '';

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
        : `Linked Section (${secId})`;
      return { sectionId: secId, label };
    });
  })();

  const handleSelectOverride = (token: ResolvedTokenInfo, optionId: string | null) => {
    onOverrideVariable(token.key, optionId);
    setOpenTokenKey(null);
  };

  return (
    <div className="cr-deck" data-testid="live-operating-deck">
      {/* Global Switches + Jump Back */}
      <section className="cr-toolbar" aria-label="Global display switches">
        <button
          type="button"
          className={`cr-btn ${isStandby ? 'cr-btn-warning' : ''}`}
          disabled={!canControl || busy}
          onClick={onToggleMode}
          data-testid="toggle-standby-btn"
        >
          {isStandby ? '⏸ Standby Active — Tap to Resume' : '● Live — Switch to Standby'}
        </button>

        <button
          type="button"
          className="cr-btn"
          disabled={!canControl || busy}
          onClick={onToggleTheme}
          data-testid="toggle-theme-btn"
        >
          {isWarmLight ? '☀ Warm Light (Switch Dark)' : '☾ Warm Dark (Switch Light)'}
        </button>

        {onToggleSilentPrayers && (
          <button
            type="button"
            className={`cr-btn ${showSilentPrayers ? 'cr-btn-primary' : ''}`}
            disabled={!canControl || busy}
            onClick={onToggleSilentPrayers}
            data-testid="toggle-silent-prayers-btn"
            title="When off, Next/Previous skip silent priest prayers"
          >
            {showSilentPrayers ? '🔊 Silent Prayers: Shown' : '🔇 Silent Prayers: Skipped'}
          </button>
        )}

        {onToggleInstructions && (
          <button
            type="button"
            className={`cr-btn ${showInstructions ? 'cr-btn-primary' : ''}`}
            disabled={!canControl || busy}
            onClick={onToggleInstructions}
            data-testid="toggle-instructions-btn"
            title="When off, liturgical instructions/rubrics are hidden on congregation tablets and instruction-only chunks are skipped"
          >
            {showInstructions ? '📋 Instructions: Shown' : '📋 Instructions: Hidden'}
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

        <button
          type="button"
          className="cr-btn cr-btn-return"
          disabled={!canControl || busy || jumpBackCount === 0}
          onClick={onReturn}
          data-testid="jump-back-btn"
        >
          ↩ Return{jumpBackCount > 0 ? ` (${jumpBackCount})` : ''}
        </button>
      </section>

      {/* Quick-Pin Frequent Responses */}
      {quickPins.length > 0 && (
        <section className="cr-quick-pins" aria-label="Quick-Pin frequent prayers" data-testid="quick-pins-bar">
          <span className="cr-pins-label">Quick Pins:</span>
          {quickPins.map((pin) => (
            <button
              key={pin.sectionId}
              type="button"
              className="cr-pin-chip"
              disabled={!canControl || busy || !pin.firstChunkId}
              onClick={() => pin.firstChunkId && onJumpToChunk(pin.firstChunkId)}
              data-testid={`quick-pin-${pin.sectionId}`}
            >
              📌 {pin.titleEn}
            </button>
          ))}
        </section>
      )}

      {/* Current Live Stanza Card */}
      <section
        className={`cr-live-preview-panel ${isStandby ? 'cr-panel-standby' : ''}`}
        aria-label="Currently live on tablets"
      >
        <div className="cr-panel-header">
          <div>
            <span className="cr-eyebrow">
              {isStandby ? 'Tablets in Standby (Next Resume Position)' : 'Live On Tablets'}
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

        {chunk ? (
          <>
            {!showInstructions &&
            chunk.blocks.length > 0 &&
            chunk.blocks.every((b) => b.type === 'rubric' || b.type === 'cross_ref') ? (
              <p className="cr-muted" data-testid="hidden-instruction-notice">
                Instructions are currently hidden on tablets. Press <strong>Next →</strong> or switch{' '}
                <strong>Instructions</strong> to Shown to display this note.
              </p>
            ) : (
              <StanzaView chunk={chunk} compact hideInstructions={!showInstructions} />
            )}

            {/* Cross-Reference 1-Tap Jump Links */}
            {crossRefLinks.length > 0 && (
              <div className="cr-cross-refs" data-testid="cross-refs-bar">
                {crossRefLinks.map((link) => (
                  <button
                    key={link.sectionId}
                    type="button"
                    className="cr-btn cr-btn-crossref"
                    disabled={!canControl || busy}
                    onClick={() => onJumpToSection(link.sectionId)}
                    data-testid={`crossref-btn-${link.sectionId}`}
                  >
                    ↗ Jump to {link.label}
                  </button>
                ))}
              </div>
            )}

            {/* Dynamic Substituted Phrases Inspector & Override Popover */}
            {chunk.resolvedTokens.length > 0 && (
              <div className="cr-tokens-bar" data-testid="resolved-tokens-bar">
                <span className="cr-tokens-heading">Seasonal / Profile Words:</span>
                {chunk.resolvedTokens.map((tok) => {
                  const hasOptions = tok.availableOptions.length > 0;
                  const isOpen = openTokenKey === tok.key;
                  return (
                    <div key={tok.key} className="cr-token-wrap">
                      <button
                        type="button"
                        className={`cr-token-chip ${tok.source === 'Override' ? 'cr-token-overridden' : ''}`}
                        disabled={!hasOptions || !canControl || busy}
                        onClick={() => setOpenTokenKey(isOpen ? null : tok.key)}
                        data-testid={`token-chip-${tok.key}`}
                      >
                        <span className="cr-token-key">{tok.key}:</span>{' '}
                        <span className="cr-token-val">{tok.valueEn || '(blank)'}</span>
                        {tok.source === 'Override' && <span className="cr-token-tag">Override</span>}
                        {hasOptions && <span className="cr-token-caret">▾</span>}
                      </button>

                      {isOpen && hasOptions && (
                        <div className="cr-token-popover" role="menu" data-testid={`token-popover-${tok.key}`}>
                          <button
                            type="button"
                            className="cr-token-option"
                            onClick={() => handleSelectOverride(tok, null)}
                          >
                            <strong>Auto (Coptic Calendar Default)</strong>
                          </button>
                          {tok.availableOptions.map((opt) => (
                            <button
                              key={opt.id}
                              type="button"
                              className={`cr-token-option ${tok.selectedOptionId === opt.id ? 'is-selected' : ''}`}
                              onClick={() => handleSelectOverride(tok, opt.id)}
                              data-testid={`token-opt-${opt.id}`}
                            >
                              <span>{opt.valueEn}</span>
                              {opt.valueAr && (
                                <span className="cr-token-opt-ar" dir="rtl">
                                  {opt.valueAr}
                                </span>
                              )}
                            </button>
                          ))}
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </>
        ) : (
          <p className="cr-muted">Select a stanza from the TOC, Search, or Quick Pins to begin.</p>
        )}
      </section>

      {/* Dimmed Next Stanza Preview */}
      <section className="cr-next-preview" aria-label="Up next preview" data-testid="next-stanza-preview">
        <span className="cr-eyebrow">Up Next</span>
        {state?.nextChunkPreview ? (
          <div className="cr-next-preview-body">
            <div className="cr-next-meta">
              <strong>{state.nextChunkPreview.sectionTitleEn}</strong>
              {state.nextChunkPreview.label && <span> · {state.nextChunkPreview.label}</span>}
            </div>
            <div className="cr-next-lines">
              {state.nextChunkPreview.firstLineEn && <span>{state.nextChunkPreview.firstLineEn}</span>}
              {state.nextChunkPreview.firstLineAr && (
                <span dir="rtl" className="cr-next-ar">
                  {state.nextChunkPreview.firstLineAr}
                </span>
              )}
            </div>
          </div>
        ) : (
          <span className="cr-muted">End of current book flow</span>
        )}
      </section>

      {/* Big Thumb-Friendly Prev / Next Bar */}
      <div className="cr-quick-step-bar">
        {onPrevSection && (
          <button
            type="button"
            className="cr-btn cr-btn-sec-step"
            disabled={!canControl || !state?.prevSectionFirstChunkId || busy}
            onClick={onPrevSection}
            title="Jump to start of previous section"
            data-testid="nav-prev-section-btn"
          >
            ⏮ Prev Section
          </button>
        )}
        <button
          type="button"
          className="cr-btn cr-btn-nav"
          disabled={!canControl || !effectiveCanPrev || busy}
          onClick={onPrev}
          data-testid="nav-prev-btn"
        >
          ← Previous
        </button>
        <button
          type="button"
          className="cr-btn cr-btn-nav cr-btn-primary"
          disabled={!canControl || !effectiveCanNext || busy}
          onClick={onNext}
          data-testid="nav-next-btn"
        >
          Next →
        </button>
        {onNextSection && (
          <button
            type="button"
            className="cr-btn cr-btn-sec-step"
            disabled={!canControl || !state?.nextSectionFirstChunkId || busy}
            onClick={onNextSection}
            title={
              state?.nextSectionTitleEn
                ? `Skip entire section → ${state.nextSectionTitleEn}`
                : 'Skip current section'
            }
            data-testid="nav-next-section-btn"
          >
            Skip Section ⏭
          </button>
        )}
      </div>
    </div>
  );
}
