import type { ChunkBlock, SectionBlockStreamItem } from '../types/live';

export type DynamicFitMode = 'auto' | 'tablet-10' | 'tablet-8' | 'tv-16-9' | 'fixed';

export interface FitModeOption {
  id: DynamicFitMode;
  label: string;
}

export const FIT_MODE_OPTIONS: FitModeOption[] = [
  { id: 'auto', label: 'Fit: Dynamic (My Screen)' },
  { id: 'tablet-10', label: 'Fit: 10" Tablet' },
  { id: 'tablet-8', label: 'Fit: 8" Tablet' },
  { id: 'tv-16-9', label: 'Fit: TV / Projector' },
  { id: 'fixed', label: 'Fit: Fixed Chunks' }
];

export const DYNAMIC_FIT_STORAGE_KEY = 'cr.dynamicFitMode';

export function loadStoredFitMode(): DynamicFitMode {
  try {
    const raw = window.localStorage.getItem(DYNAMIC_FIT_STORAGE_KEY);
    if (raw === 'auto' || raw === 'tablet-10' || raw === 'tablet-8' || raw === 'tv-16-9' || raw === 'fixed') {
      return raw;
    }
  } catch {
    // ignore storage errors
  }
  return 'auto';
}

export function saveStoredFitMode(mode: DynamicFitMode): void {
  try {
    window.localStorage.setItem(DYNAMIC_FIT_STORAGE_KEY, mode);
  } catch {
    // ignore storage errors
  }
}

export interface ViewportBudget {
  widthPx: number;
  heightPx: number;
}

export function getViewportBudget(fitMode: DynamicFitMode, containerEl?: HTMLElement | null): ViewportBudget {
  switch (fitMode) {
    case 'tablet-10':
      return { widthPx: 1120, heightPx: 480 };
    case 'tablet-8':
      return { widthPx: 920, heightPx: 350 };
    case 'tv-16-9':
      return { widthPx: 1680, heightPx: 740 };
    case 'auto':
    default: {
      if (containerEl && containerEl.clientWidth > 200 && containerEl.clientHeight > 160) {
        // Leave comfortable breathing room inside the stage so congregation tablets never clip
        return {
          widthPx: Math.max(320, Math.round(containerEl.clientWidth - 28)),
          heightPx: Math.max(220, Math.round(containerEl.clientHeight - 28))
        };
      }
      const winW = typeof window !== 'undefined' && window.innerWidth > 200 ? window.innerWidth : 1120;
      const winH = typeof window !== 'undefined' && window.innerHeight > 300 ? window.innerHeight : 760;
      return {
        widthPx: Math.max(320, Math.min(1400, winW - 64)),
        heightPx: Math.max(240, Math.round(winH - 250))
      };
    }
  }
}

export interface DynamicPage {
  pageIndex: number;
  startBlockIndex: number;
  endBlockIndex: number;
  sourceChunkId: string;
  items: SectionBlockStreamItem[];
}

export type BlockHeightMeasurer = (
  item: SectionBlockStreamItem,
  columns: string[],
  widthPx: number,
  showSpeakerHeader: boolean
) => number;

const SPEAKER_HEADER_HEIGHT_PX = 34;
const BLOCK_GAP_PX = 14;

function getBlockSpeakerKey(block: ChunkBlock, isInaudible: boolean): string | null {
  const isRubric = block.type === 'rubric' || block.type === 'cross_ref';
  const isHeading = block.type === 'heading' || block.type === 'subheading';
  if (isRubric || isHeading) return null;
  if (!block.speaker || block.speaker === 'None') return null;
  return `${block.speaker}:${isInaudible ? 'silent' : 'audible'}`;
}

function getColumnText(block: ChunkBlock, col: string): string {
  if (col === 'en') return block.en ?? '';
  if (col === 'cop') return block.cop ?? block.el ?? '';
  if (col === 'ar') return block.ar ?? '';
  return '';
}

function estimateLines(text: string, charsPerLine: number): number {
  if (!text.trim()) return 0;
  const paragraphs = text.split(/\r?\n/);
  let total = 0;
  for (const para of paragraphs) {
    const trimmed = para.trim();
    if (!trimmed) continue;
    total += Math.max(1, Math.ceil(trimmed.length / Math.max(8, charsPerLine)));
  }
  return Math.max(1, total);
}

/**
 * Deterministic height estimator matching `.cr-stanza` typography and column ratios.
 * Used as a fallback in jsdom/unit tests and whenever DOM layout measurement isn't available.
 */
export function estimateBlockHeightPx(
  item: SectionBlockStreamItem,
  columns: string[],
  widthPx: number,
  showSpeakerHeader: boolean
): number {
  const block = item.block;
  const isRubric = block.type === 'rubric' || block.type === 'cross_ref';
  const isHeading = block.type === 'heading' || block.type === 'subheading';

  const normalizedCols = columns.filter((c) => c === 'en' || c === 'cop' || c === 'ar');
  const activeCols =
    isRubric || isHeading
      ? normalizedCols.filter((c) => Boolean(getColumnText(block, c).trim()))
      : normalizedCols;
  const cols = activeCols.length > 0 ? activeCols : normalizedCols.length > 0 ? normalizedCols : ['en'];

  const gapTotal = Math.max(0, cols.length - 1) * 18;
  const colWidth = Math.max(140, (widthPx - gapTotal) / cols.length);

  let maxColHeight = 28;
  for (const col of cols) {
    const text = getColumnText(block, col);
    if (!text.trim()) continue;
    // Approximate average character advance & line-height per script at default reading size
    const charWidthPx = col === 'ar' ? 10.2 : col === 'cop' ? 11.4 : isHeading ? 12.0 : 9.8;
    const lineHeightPx = col === 'ar' ? 36 : col === 'cop' ? 32 : isHeading ? 34 : isRubric ? 25 : 30;
    const charsPerLine = Math.max(10, Math.floor(colWidth / charWidthPx));
    const lines = estimateLines(text, charsPerLine);
    const colHeight = lines * lineHeightPx;
    if (colHeight > maxColHeight) {
      maxColHeight = colHeight;
    }
  }

  const headerPx = showSpeakerHeader ? SPEAKER_HEADER_HEIGHT_PX : 0;
  const paddingPx = isHeading ? 14 : 8;
  return Math.ceil(headerPx + maxColHeight + paddingPx);
}

/**
 * Measures real rendered block heights inside a hidden offscreen DOM probe styled with
 * the exact `.cr-stanza` classes at `widthPx`. Returns null in non-layout environments (jsdom).
 */
export function createDomBlockMeasurer(
  items: SectionBlockStreamItem[],
  columns: string[],
  widthPx: number
): BlockHeightMeasurer | null {
  if (typeof document === 'undefined' || !document.body || items.length === 0) {
    return null;
  }

  const normalizedCols = columns.filter((c) => c === 'en' || c === 'cop' || c === 'ar');
  const cols = normalizedCols.length > 0 ? normalizedCols : ['en'];

  const probe = document.createElement('div');
  probe.className = 'cr-stanza cr-stanza-compact';
  probe.setAttribute('aria-hidden', 'true');
  probe.style.position = 'fixed';
  probe.style.left = '-99999px';
  probe.style.top = '0';
  probe.style.visibility = 'hidden';
  probe.style.pointerEvents = 'none';
  probe.style.width = `${widthPx}px`;
  probe.style.maxWidth = `${widthPx}px`;

  // Measure speaker row once
  const headerProbe = document.createElement('div');
  headerProbe.className = 'cr-speaker-row';
  headerProbe.innerHTML =
    '<span class="cr-speaker-badge cr-speaker-p">P</span><span class="cr-speaker-label">Priest</span>';
  probe.appendChild(headerProbe);

  const blockEls: HTMLElement[] = [];
  for (const item of items) {
    const blk = item.block;
    const isRubric = blk.type === 'rubric' || blk.type === 'cross_ref';
    const isHeading = blk.type === 'heading' || blk.type === 'subheading';
    const sec = document.createElement('section');
    sec.className = `cr-block cr-block-${blk.type}`;

    const blockCols =
      isRubric || isHeading ? cols.filter((c) => Boolean(getColumnText(blk, c).trim())) : cols;
    const renderCols = blockCols.length > 0 ? blockCols : cols;

    const grid = document.createElement('div');
    grid.className = `cr-columns cr-cols-${renderCols.length}`;
    for (const col of renderCols) {
      const cell = document.createElement('div');
      cell.className = `cr-cell cr-lang-${col}${isRubric ? ' cr-text-rubric' : ''}${isHeading ? ' cr-text-heading' : ''}`;
      if (col === 'ar') cell.dir = 'rtl';
      cell.textContent = getColumnText(blk, col);
      grid.appendChild(cell);
    }
    sec.appendChild(grid);
    probe.appendChild(sec);
    blockEls.push(sec);
  }

  document.body.appendChild(probe);
  try {
    const measuredHeaderH = headerProbe.getBoundingClientRect().height;
    const firstBlockH = blockEls[0]?.getBoundingClientRect().height ?? 0;
    // In jsdom, getBoundingClientRect() returns 0 — fall back to estimator
    if (firstBlockH <= 0) {
      return null;
    }

    const headerHeight = measuredHeaderH > 0 ? Math.ceil(measuredHeaderH) + 6 : SPEAKER_HEADER_HEIGHT_PX;
    const heightsByIndex = new Map<number, number>();
    for (let i = 0; i < items.length; i++) {
      heightsByIndex.set(items[i].index, Math.ceil(blockEls[i].getBoundingClientRect().height));
    }

    return (item, _cols, _w, showSpeakerHeader) => {
      const base = heightsByIndex.get(item.index) ?? 32;
      return base + (showSpeakerHeader ? headerHeight : 0);
    };
  } finally {
    probe.remove();
  }
}

/**
 * Packs a section's ordered multi-role block stream into zero-scroll pages for the target viewport.
 *
 * Key invariants:
 * - Preserves exact speaker transitions (`Priest -> Deacon -> Priest -> Congregation -> Priest`).
 * - First block on every page always pays for its speaker header (so the congregation always knows who speaks).
 * - Consecutive blocks with the same `(speaker, isInaudible)` on the same page share ONE header (matching `StanzaView`).
 * - Keeps headings attached to their immediately following prayer block whenever possible.
 * - Every block appears on exactly one page; an oversized single block gets its own page cleanly.
 */
export function paginateSectionBlocks(
  items: SectionBlockStreamItem[],
  columns: string[],
  budget: ViewportBudget,
  measurer?: BlockHeightMeasurer | null
): DynamicPage[] {
  if (items.length === 0) return [];

  const measure: BlockHeightMeasurer = measurer ?? estimateBlockHeightPx;
  const maxHeight = Math.max(160, budget.heightPx);
  const pages: DynamicPage[] = [];

  let currentItems: SectionBlockStreamItem[] = [];
  let currentHeight = 0;
  let lastSpeakerKey: string | null = null;

  const flushPage = () => {
    if (currentItems.length === 0) return;
    pages.push({
      pageIndex: pages.length,
      startBlockIndex: currentItems[0].index,
      endBlockIndex: currentItems[currentItems.length - 1].index,
      sourceChunkId: currentItems[0].sourceChunkId,
      items: currentItems
    });
    currentItems = [];
    currentHeight = 0;
    lastSpeakerKey = null;
  };

  for (let i = 0; i < items.length; i++) {
    const item = items[i];
    const isHeading = item.block.type === 'heading' || item.block.type === 'subheading';
    const speakerKey = getBlockSpeakerKey(item.block, Boolean(item.isInaudible || item.block.isInaudible));

    // Check if showing speaker header on current page
    const showHeaderOnCurrent = Boolean(speakerKey && speakerKey !== lastSpeakerKey);
    const gap = currentItems.length > 0 ? BLOCK_GAP_PX : 0;
    const itemHeightOnCurrent = measure(item, columns, budget.widthPx, showHeaderOnCurrent);

    // Avoid stranding a heading alone at the bottom of a page: require room for the heading + next block if there is one
    let lookaheadHeight = 0;
    if (isHeading && currentItems.length > 0 && i + 1 < items.length) {
      const nextItem = items[i + 1];
      const nextSpeaker = getBlockSpeakerKey(
        nextItem.block,
        Boolean(nextItem.isInaudible || nextItem.block.isInaudible)
      );
      lookaheadHeight = BLOCK_GAP_PX + measure(nextItem, columns, budget.widthPx, Boolean(nextSpeaker));
    }

    let flushed = false;
    if (currentItems.length > 0 && currentHeight + gap + itemHeightOnCurrent + lookaheadHeight > maxHeight) {
      flushPage();
      flushed = true;
    }

    const showHeaderAfterFlush = flushed ? Boolean(speakerKey && speakerKey !== lastSpeakerKey) : showHeaderOnCurrent;
    const gapAfterFlush = currentItems.length > 0 ? BLOCK_GAP_PX : 0;
    const finalHeight = flushed
      ? measure(item, columns, budget.widthPx, showHeaderAfterFlush)
      : itemHeightOnCurrent;

    currentItems.push(item);
    currentHeight += gapAfterFlush + finalHeight;

    if (isHeading) {
      lastSpeakerKey = null;
    } else if (speakerKey) {
      lastSpeakerKey = speakerKey;
    }
  }

  flushPage();
  return pages;
}

export function findPageIndexForBlock(pages: DynamicPage[], blockIndex: number): number {
  if (pages.length === 0) return 0;
  const idx = pages.findIndex((p) => blockIndex >= p.startBlockIndex && blockIndex <= p.endBlockIndex);
  return idx >= 0 ? idx : 0;
}

export function findPageIndexForChunk(pages: DynamicPage[], chunkId: string | null | undefined): number {
  if (pages.length === 0 || !chunkId) return 0;
  const idx = pages.findIndex((p) => p.items.some((it) => it.sourceChunkId === chunkId));
  return idx >= 0 ? idx : 0;
}
