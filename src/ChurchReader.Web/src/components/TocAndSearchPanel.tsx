import { useEffect, useState } from 'react';
import {
  adminApi,
  type BookSummary,
  type DailyReadingItem,
  type EvaluatedBookToc,
  type SearchHit,
  type TocSectionNode
} from '../api/adminApi';

interface TocAndSearchPanelProps {
  activeTab: 'toc' | 'search';
  onTabChange: (tab: 'toc' | 'search') => void;
  activeBookId?: string | null;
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

interface GroupedSlotEntry {
  kind: 'single' | 'slot';
  slotKey?: string;
  nodes: TocSectionNode[];
}

function groupSiblingsBySlot(nodes: TocSectionNode[]): GroupedSlotEntry[] {
  const result: GroupedSlotEntry[] = [];
  const emittedSlots = new Set<string>();

  for (const node of nodes) {
    if (!node.slotKey) {
      result.push({ kind: 'single', nodes: [node] });
    } else if (!emittedSlots.has(node.slotKey)) {
      emittedSlots.add(node.slotKey);
      const group = nodes.filter((n) => n.slotKey === node.slotKey);
      result.push({ kind: 'slot', slotKey: node.slotKey, nodes: group });
    }
  }
  return result;
}

function collectAllSectionIds(nodes: TocSectionNode[]): string[] {
  const ids: string[] = [];
  const walk = (list: TocSectionNode[]) => {
    for (const n of list) {
      ids.push(n.id);
      walk(n.children);
    }
  };
  walk(nodes);
  return ids;
}

function sectionContainsChunk(node: TocSectionNode, chunkId?: string | null): boolean {
  if (!chunkId) return false;
  if (node.chunks.some((c) => c.id === chunkId)) return true;
  return node.children.some((child) => sectionContainsChunk(child, chunkId));
}

function findAncestorSectionIdsForChunk(nodes: TocSectionNode[], chunkId?: string | null): string[] | null {
  if (!chunkId) return null;
  for (const node of nodes) {
    if (node.chunks.some((c) => c.id === chunkId)) {
      return [node.id];
    }
    const childPath = findAncestorSectionIdsForChunk(node.children, chunkId);
    if (childPath) {
      return [node.id, ...childPath];
    }
  }
  return null;
}

function renderHighlightedSnippet(snippet: string) {
  // Safely render <mark>...</mark> returned by SQLite FTS5 snippet() without dangerouslySetInnerHTML
  const parts = snippet.split(/(<mark>.*?<\/mark>)/g);
  return parts.map((part, i) => {
    if (part.startsWith('<mark>') && part.endsWith('</mark>')) {
      return <mark key={i}>{part.slice(6, -7)}</mark>;
    }
    return <span key={i}>{part}</span>;
  });
}

export function TocAndSearchPanel({
  activeTab,
  onTabChange,
  activeBookId,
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
}: TocAndSearchPanelProps) {
  const [books, setBooks] = useState<BookSummary[]>(initialBooks ?? []);
  const [selectedBookId, setSelectedBookId] = useState<string>(
    activeBookId || initialBooks?.[0]?.id || initialToc?.book.id || ''
  );
  const [toc, setToc] = useState<EvaluatedBookToc | null>(initialToc ?? null);
  const [readings, setReadings] = useState<DailyReadingItem[]>(initialReadings ?? []);
  const [expandedSections, setExpandedSections] = useState<Record<string, boolean>>({});
  const [expandedOtherSlots, setExpandedOtherSlots] = useState<Record<string, boolean>>({});
  const [groupSeasonalSlots, setGroupSeasonalSlots] = useState(false);

  // Auto-sync the TOC to the currently live book whenever the active book changes
  useEffect(() => {
    if (!activeBookId) return;
    setSelectedBookId((prev) => {
      if (prev === activeBookId) return prev;
      setExpandedSections({});
      setExpandedOtherSlots({});
      return activeBookId;
    });
  }, [activeBookId]);

  // Search state
  const [query, setQuery] = useState('');
  const [searchBookFilter, setSearchBookFilter] = useState('');
  const [hits, setHits] = useState<SearchHit[]>([]);
  const [searching, setSearching] = useState(false);

  // Load books list
  useEffect(() => {
    if (disableNetwork || initialBooks !== undefined) return;
    adminApi
      .getBooks()
      .then((list) => {
        setBooks(list);
        setSelectedBookId((prev) => prev || list[0]?.id || '');
      })
      .catch(() => {});
  }, [disableNetwork, initialBooks]);

  // Load evaluated TOC whenever selectedBookId or active Coptic date/season changes
  useEffect(() => {
    if (disableNetwork || !selectedBookId) return;
    if (
      initialToc &&
      initialToc.book.id === selectedBookId &&
      !copticDateOverride &&
      !seasonOverride &&
      !dayOfWeekOverride &&
      !useVespersNextDay
    ) {
      return;
    }
    adminApi
      .getBookToc(selectedBookId, {
        copticDate: copticDateOverride ?? undefined,
        vespers: useVespersNextDay,
        seasonOverride: seasonOverride ?? undefined,
        dayOfWeekOverride: dayOfWeekOverride ?? undefined
      })
      .then(setToc)
      .catch(() => {});
  }, [disableNetwork, selectedBookId, copticDateOverride, seasonOverride, dayOfWeekOverride, useVespersNextDay, initialToc]);

  // Load Today's Readings whenever active Coptic date/season changes
  useEffect(() => {
    if (disableNetwork || initialReadings !== undefined) return;
    adminApi
      .getTodayReadings({
        copticDate: copticDateOverride ?? undefined,
        vespers: useVespersNextDay,
        seasonOverride: seasonOverride ?? undefined,
        dayOfWeekOverride: dayOfWeekOverride ?? undefined
      })
      .then((res) => setReadings(res.readings))
      .catch(() => {});
  }, [disableNetwork, copticDateOverride, seasonOverride, dayOfWeekOverride, useVespersNextDay, initialReadings]);

  // Debounced live multilingual search
  useEffect(() => {
    const trimmed = query.trim();
    if (!trimmed) {
      setHits([]);
      setSearching(false);
      return;
    }

    const timer = window.setTimeout(async () => {
      setSearching(true);
      try {
        const res = await adminApi.search(trimmed, searchBookFilter || undefined);
        setHits(res);
      } catch {
        setHits([]);
      } finally {
        setSearching(false);
      }
    }, 150);

    return () => window.clearTimeout(timer);
  }, [query, searchBookFilter]);

  const toggleSection = (sectionId: string) => {
    setExpandedSections((prev) => ({ ...prev, [sectionId]: !prev[sectionId] }));
  };

  const collapseAllSections = () => {
    setExpandedSections({});
    setExpandedOtherSlots({});
  };

  const expandAllSections = () => {
    if (!toc) return;
    const next: Record<string, boolean> = {};
    for (const id of collectAllSectionIds(toc.sections)) {
      next[id] = true;
    }
    setExpandedSections(next);
  };

  const hasAnyExpanded = Object.values(expandedSections).some(Boolean);
  const liveChunkPath = toc && activeChunkId ? findAncestorSectionIdsForChunk(toc.sections, activeChunkId) : null;

  const locateCurrentChunk = () => {
    if (!liveChunkPath || liveChunkPath.length === 0) return;
    const next: Record<string, boolean> = {};
    for (const id of liveChunkPath) {
      next[id] = true;
    }
    setExpandedSections(next);
    window.setTimeout(() => {
      const el = document.querySelector<HTMLElement>(`[data-testid="toc-chunk-${activeChunkId}"]`);
      el?.scrollIntoView?.({ block: 'center', behavior: 'smooth' });
    }, 40);
  };

  const toggleOtherSlot = (slotKey: string) => {
    setExpandedOtherSlots((prev) => ({ ...prev, [slotKey]: !prev[slotKey] }));
  };

  const [skipBusyId, setSkipBusyId] = useState<string | null>(null);

  const handleToggleSectionSkip = async (node: TocSectionNode) => {
    const nextSkipped = !Boolean(node.isSkipped);
    setSkipBusyId(node.id);
    try {
      await adminApi.setSectionSkipped(node.id, nextSkipped);
      const patchNodes = (list: TocSectionNode[]): TocSectionNode[] =>
        list.map((item) =>
          item.id === node.id
            ? { ...item, isSkipped: nextSkipped }
            : item.children.length > 0
              ? { ...item, children: patchNodes(item.children) }
              : item
        );
      setToc((prev) => (prev ? { ...prev, sections: patchNodes(prev.sections) } : prev));
    } catch {
      // ignore transient error
    } finally {
      setSkipBusyId(null);
    }
  };

  const renderSectionNode = (node: TocSectionNode, depth: number) => {
    const groupedChildren = groupSeasonalSlots ? groupSiblingsBySlot(node.children) : null;
    const visibleChunks = showInstructions
      ? node.chunks
      : node.chunks.filter((ch) => !ch.isInstructionOnly || ch.id === activeChunkId);
    const hasContent = visibleChunks.length > 0 || node.children.length > 0;
    const isExpanded = Boolean(expandedSections[node.id]);
    const hasLiveChunk = sectionContainsChunk(node, activeChunkId);
    const countBadge =
      node.children.length > 0
        ? `${node.children.length}`
        : visibleChunks.length > 0
          ? `${visibleChunks.length}`
          : null;

    const isOutOfSeason = Boolean(node.liturgicalRuleJson) && !node.isSelectedForSlot;
    const isSkipped = Boolean(node.isSkipped);

    return (
      <div
        key={node.id}
        className={`cr-toc-section cr-toc-depth-${Math.min(depth, 2)} ${hasLiveChunk ? 'has-live-chunk' : ''} ${isOutOfSeason ? 'is-out-of-season' : ''} ${isSkipped ? 'is-skipped-section' : ''}`}
        data-section-id={node.id}
      >
        <div className="cr-toc-section-row">
          <button
            type="button"
            className="cr-toc-section-title cr-toc-section-toggle"
            aria-expanded={hasContent ? isExpanded : undefined}
            onClick={() => hasContent && toggleSection(node.id)}
            data-testid={`toc-toggle-${node.id}`}
          >
            <span className="cr-toc-title-left">
              <span className="cr-toc-chevron" aria-hidden="true">
                {hasContent ? (isExpanded ? '▾' : '▸') : '·'}
              </span>
              {hasLiveChunk && (
                <span className="cr-toc-live-dot" title="Contains currently live prayer" aria-hidden="true">
                  ●
                </span>
              )}
              <span>{node.titleEn}</span>
              {isSkipped && (
                <span className="cr-mini-tag cr-mini-skipped" title="Skipped during Next/Previous flow">
                  Skipped
                </span>
              )}
              {node.hasCommentary && (
                <span className="cr-mini-tag cr-mini-commentary" title="Section has optional tablet commentary">
                  📖 Commentary
                </span>
              )}
              {node.slotKey && node.isSelectedForSlot && (
                <span className="cr-mini-tag cr-mini-seasonal">★ In Season</span>
              )}
              {isOutOfSeason && (
                <span className="cr-mini-tag cr-mini-offseason" title="Skipped by Next/Previous for current season">
                  Off-Season
                </span>
              )}
              {countBadge && <span className="cr-toc-count">{countBadge}</span>}
            </span>
            {node.titleAr && (
              <span className="cr-toc-title-ar" dir="rtl">
                {node.titleAr}
              </span>
            )}
          </button>
          <button
            type="button"
            className={`cr-toc-skip-btn ${isSkipped ? 'is-skipped' : ''}`}
            disabled={!canControl || busy || skipBusyId === node.id}
            onClick={() => void handleToggleSectionSkip(node)}
            title={isSkipped ? 'Include this section in Next/Previous flow again' : 'Skip this whole section in Next/Previous flow'}
            data-testid={`toc-skip-${node.id}`}
          >
            {isSkipped ? 'Unskip' : 'Skip'}
          </button>
        </div>

        {isExpanded && visibleChunks.length > 0 && (
          <div className="cr-toc-chunks">
            {visibleChunks.map((ch) => {
              const isActive = ch.id === activeChunkId;
              return (
                <button
                  key={ch.id}
                  type="button"
                  className={`cr-toc-chunk-btn ${isActive ? 'is-active' : ''} ${!ch.matchesActiveDate ? 'is-out-of-season' : ''}`}
                  disabled={!canControl || busy}
                  onClick={() => onSelectChunk(ch.id)}
                  data-testid={`toc-chunk-${ch.id}`}
                >
                  <span className="cr-toc-chunk-speaker">{ch.speakerRole !== 'None' ? ch.speakerRole : '·'}</span>
                  <span className="cr-toc-chunk-label">{ch.label || ch.id}</span>
                  {ch.isInstructionOnly && <span className="cr-mini-tag">Instructions</span>}
                  {ch.isInaudible && <span className="cr-mini-tag">Silent</span>}
                  {!ch.matchesActiveDate && (
                    <span className="cr-mini-tag cr-mini-offseason" title="Skipped by Next/Previous for current season">
                      Off-Season
                    </span>
                  )}
                  {ch.isSeasonal && ch.matchesActiveDate && (
                    <span className="cr-mini-tag cr-mini-seasonal">In Season</span>
                  )}
                </button>
              );
            })}
          </div>
        )}

        {isExpanded && node.children.length > 0 && (
          <div className="cr-toc-children">
            {groupedChildren
              ? groupedChildren.map((entry, idx) => {
                  if (entry.kind === 'single') {
                    return renderSectionNode(entry.nodes[0], depth + 1);
                  }

                  const slotKey = entry.slotKey ?? `slot-${idx}`;
                  const activeVariants = entry.nodes.filter((n) => n.isSelectedForSlot);
                  const otherVariants = entry.nodes.filter((n) => !n.isSelectedForSlot);
                  const isSlotExpanded = Boolean(expandedOtherSlots[slotKey]);

                  return (
                    <div key={slotKey} className="cr-toc-slot-group" data-testid={`slot-group-${slotKey}`}>
                      {activeVariants.map((v) => renderSectionNode(v, depth + 1))}

                      {otherVariants.length > 0 && (
                        <div className="cr-other-seasons">
                          <button
                            type="button"
                            className="cr-other-seasons-toggle"
                            onClick={() => toggleOtherSlot(slotKey)}
                            data-testid={`other-seasons-toggle-${slotKey}`}
                          >
                            {isSlotExpanded ? '▾' : '▸'} Other Seasons ({otherVariants.length})
                          </button>
                          {isSlotExpanded && (
                            <div className="cr-other-seasons-list">
                              {otherVariants.map((v) => renderSectionNode(v, depth + 1))}
                            </div>
                          )}
                        </div>
                      )}
                    </div>
                  );
                })
              : node.children.map((child) => renderSectionNode(child, depth + 1))}
          </div>
        )}
      </div>
    );
  };

  return (
    <aside className="cr-nav-panel" aria-label="Book table of contents and search" data-testid="toc-search-panel">
      <div className="cr-nav-tabs" role="tablist">
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'toc'}
          className={`cr-nav-tab ${activeTab === 'toc' ? 'is-active' : ''}`}
          onClick={() => onTabChange('toc')}
          data-testid="tab-toc"
        >
          📖 Ordered TOC
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={activeTab === 'search'}
          className={`cr-nav-tab ${activeTab === 'search' ? 'is-active' : ''}`}
          onClick={() => onTabChange('search')}
          data-testid="tab-search"
        >
          🔍 Search
        </button>
      </div>

      {activeTab === 'toc' ? (
        <div className="cr-toc-body">
          {/* 1-Tap Today's Readings Shortcut */}
          {readings.length > 0 && (
            <div className="cr-today-readings" data-testid="today-readings-card">
              <div className="cr-eyebrow">Today&apos;s Readings</div>
              {readings.map((item) => {
                const firstChunk = item.chunks[0];
                return (
                  <button
                    key={item.section.id}
                    type="button"
                    className="cr-reading-btn"
                    disabled={!canControl || busy || !firstChunk}
                    onClick={() => firstChunk && onSelectChunk(firstChunk.id)}
                    data-testid={`today-reading-${item.section.id}`}
                  >
                    <span>{item.section.titleEn}</span>
                    {item.section.titleAr && (
                      <span className="cr-toc-title-ar" dir="rtl">
                        {item.section.titleAr}
                      </span>
                    )}
                  </button>
                );
              })}
            </div>
          )}

          {/* Book Selector & Collapsible Controls */}
          <div className="cr-book-select-row">
            <label className="cr-field cr-book-select-field" style={{ flex: '1 1 auto' }}>
              <span>Prayer Book</span>
              <select
                value={selectedBookId}
                onChange={(e) => {
                  setSelectedBookId(e.target.value);
                  setExpandedSections({});
                  setExpandedOtherSlots({});
                }}
                data-testid="book-selector"
              >
                {books.map((b) => (
                  <option key={b.id} value={b.id}>
                    {b.titleEn}
                  </option>
                ))}
              </select>
            </label>
            {activeBookId && selectedBookId !== activeBookId && (
              <button
                type="button"
                className="cr-btn cr-btn-sm cr-btn-primary"
                style={{ alignSelf: 'flex-end', whiteSpace: 'nowrap' }}
                onClick={() => {
                  setSelectedBookId(activeBookId);
                  setExpandedSections({});
                  setExpandedOtherSlots({});
                }}
                data-testid="toc-back-to-active-book-btn"
              >
                ↩ Current Book
              </button>
            )}
          </div>

          {selectedBookId && onStartBookFlow && (
            <button
              type="button"
              className="cr-btn cr-btn-primary cr-btn-sm"
              style={{ width: '100%', marginBottom: '0.5rem' }}
              disabled={!canControl || busy}
              onClick={() => onStartBookFlow(selectedBookId)}
              data-testid="start-book-flow-btn"
              title="Start at the beginning and step end-to-end through prayers matching today's Coptic date & day of week"
            >
              {selectedBookId === 'kiahk-psalmody' && toc?.liturgicalDay
                ? `▶ Start Today's Psalmody (${toc.liturgicalDay.dayOfWeek} · ${toc.liturgicalDay.tune})`
                : selectedBookId === 'synaxarium' && toc?.liturgicalDay
                  ? `▶ Start Today's Synaxarium (${toc.liturgicalDay.copticDate.day} ${toc.liturgicalDay.copticDate.monthNameEn})`
                  : '▶ Start End-to-End Flow (Today)'}
            </button>
          )}

          <div className="cr-toc-controls-row">
            <button
              type="button"
              className="cr-btn cr-btn-sm cr-btn-ghost"
              disabled={!hasAnyExpanded}
              onClick={collapseAllSections}
              data-testid="toc-collapse-all-btn"
            >
              Collapse All
            </button>
            <button
              type="button"
              className="cr-btn cr-btn-sm cr-btn-ghost"
              disabled={!toc}
              onClick={expandAllSections}
              data-testid="toc-expand-all-btn"
            >
              Expand All
            </button>
            {liveChunkPath && (
              <button
                type="button"
                className="cr-btn cr-btn-sm"
                onClick={locateCurrentChunk}
                title="Expand and scroll to the currently live prayer"
                data-testid="toc-locate-current-btn"
              >
                ● Locate Live
              </button>
            )}
          </div>

          <label className="cr-checkbox-inline" style={{ marginBottom: '0.5rem', display: 'flex', gap: '0.45rem', alignItems: 'center', fontSize: '0.84rem' }}>
            <input
              type="checkbox"
              checked={groupSeasonalSlots}
              onChange={(e) => setGroupSeasonalSlots(e.target.checked)}
              data-testid="toggle-group-seasonal-slots"
            />
            <span>Collapse non-matching seasonal variants</span>
          </label>

          {/* Canonical Section Tree (Exact Book Order by default) */}
          <div className="cr-toc-tree" data-testid="toc-tree">
            {toc ? (
              toc.sections.map((node) => renderSectionNode(node, 0))
            ) : (
              <p className="cr-muted">Loading table of contents…</p>
            )}
          </div>
        </div>
      ) : (
        <div className="cr-search-body" data-testid="search-panel">
          <input
            type="search"
            className="cr-search-input"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search English, Arabic (بدون تشكيل), or Coptic…"
            data-testid="search-input"
          />

          <select
            className="cr-search-book-filter"
            value={searchBookFilter}
            onChange={(e) => setSearchBookFilter(e.target.value)}
            aria-label="Filter by book"
          >
            <option value="">All Books</option>
            {books.map((b) => (
              <option key={b.id} value={b.id}>
                {b.titleEn}
              </option>
            ))}
          </select>

          <div className="cr-search-results" data-testid="search-results">
            {searching && <p className="cr-muted">Searching…</p>}
            {!searching && query.trim() && hits.length === 0 && (
              <p className="cr-muted">No matching prayers found.</p>
            )}
            {hits.map((hit) => (
              <button
                key={hit.chunkId}
                type="button"
                className="cr-search-hit"
                disabled={!canControl || busy}
                onClick={() => onSelectChunk(hit.chunkId)}
                data-testid={`search-hit-${hit.chunkId}`}
              >
                <div className="cr-hit-meta">
                  <strong>{hit.sectionTitleEn}</strong>
                  <span className="cr-muted"> · {hit.bookTitleEn}</span>
                </div>
                <div className="cr-hit-snippet">{renderHighlightedSnippet(hit.snippet)}</div>
              </button>
            ))}
          </div>
        </div>
      )}
    </aside>
  );
}
