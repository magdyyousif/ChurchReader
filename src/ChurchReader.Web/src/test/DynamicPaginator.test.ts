import { describe, expect, it } from 'vitest';
import type { SectionBlockStreamItem } from '../types/live';
import {
  findPageIndexForBlock,
  findPageIndexForChunk,
  getViewportBudget,
  paginateSectionBlocks
} from '../utils/dynamicPaginator';

function makeBlock(
  index: number,
  sourceChunkId: string,
  speaker: string | null,
  en: string,
  type = 'verse'
): SectionBlockStreamItem {
  return {
    index,
    sourceChunkId,
    isInaudible: false,
    isSeasonal: false,
    block: {
      type,
      speaker,
      isInaudible: false,
      en,
      cop: en,
      ar: en
    }
  };
}

describe('Dynamic Runtime Multi-Role Viewport Paginator (CR-42)', () => {
  const thanksgivingStream: SectionBlockStreamItem[] = [
    makeBlock(0, 'th-1', null, 'Prayer of Thanksgiving', 'heading'),
    makeBlock(1, 'th-1', 'P', 'Let us give thanks to the beneficent and merciful God, the Father of our Lord, God, and Savior Jesus Christ.'),
    makeBlock(2, 'th-1', 'D', 'Pray.'),
    makeBlock(3, 'th-2', 'C', 'Lord have mercy.'),
    makeBlock(4, 'th-2', 'P', 'For He has covered us, helped us, guarded us, accepted us unto Himself, spared us, supported us, and brought us to this hour.'),
    makeBlock(5, 'th-3', 'P', 'Let us also ask Him, the Lord our God, the Pantocrator, to guard us in all peace this holy day and all the days of our life.'),
    makeBlock(6, 'th-3', 'D', 'Pray that God have mercy and compassion on us, hear us, help us, and accept the supplications and prayers of His saints.'),
    makeBlock(7, 'th-4', 'C', 'Lord have mercy.'),
    makeBlock(8, 'th-4', 'P', 'O Master, Lord God the Pantocrator, Father of our Lord, God, and Savior Jesus Christ, we thank You for every condition, concerning every condition, and in every condition.')
  ];

  it('packs multi-role dialogue into fewer pages on large screens and more pages on smaller tablets without dropping or duplicating any block', () => {
    const smallPages = paginateSectionBlocks(thanksgivingStream, ['en', 'cop', 'ar'], getViewportBudget('tablet-8'));
    const largePages = paginateSectionBlocks(thanksgivingStream, ['en', 'cop', 'ar'], getViewportBudget('tv-16-9'));

    expect(smallPages.length).toBeGreaterThan(largePages.length);

    // Verify complete contiguous coverage of all 9 blocks on both viewports
    for (const pages of [smallPages, largePages]) {
      const flatIndices = pages.flatMap((p) => p.items.map((it) => it.index));
      expect(flatIndices).toEqual([0, 1, 2, 3, 4, 5, 6, 7, 8]);
      for (let i = 0; i < pages.length; i++) {
        expect(pages[i].pageIndex).toBe(i);
        expect(pages[i].startBlockIndex).toBe(pages[i].items[0].index);
        expect(pages[i].endBlockIndex).toBe(pages[i].items[pages[i].items.length - 1].index);
      }
    }
  });

  it('accounts for speaker header deduplication on same-speaker blocks vs role transitions', () => {
    const headerCalls: boolean[] = [];
    const customMeasurer = (_item: SectionBlockStreamItem, _cols: string[], _w: number, showHeader: boolean) => {
      headerCalls.push(showHeader);
      return showHeader ? 90 : 60;
    };

    // 3 consecutive Priest blocks (90 + 14 + 60 + 14 + 60 = 238px <= 250px) fit on 1 page because header is only paid once!
    const sameSpeaker = [
      makeBlock(0, 'c1', 'P', 'Line 1'),
      makeBlock(1, 'c1', 'P', 'Line 2'),
      makeBlock(2, 'c2', 'P', 'Line 3')
    ];
    const samePages = paginateSectionBlocks(sameSpeaker, ['en'], { widthPx: 800, heightPx: 250 }, customMeasurer);
    expect(samePages).toHaveLength(1);
    expect(headerCalls).toEqual([true, false, false]);

    // 3 alternating speakers (P -> D -> C): 90 + 14 + 90 + 14 + 90 = 298px > 250px -> splits cleanly to 2 pages!
    headerCalls.length = 0;
    const alternating = [
      makeBlock(0, 'c1', 'P', 'Line 1'),
      makeBlock(1, 'c1', 'D', 'Line 2'),
      makeBlock(2, 'c2', 'C', 'Line 3')
    ];
    const altPages = paginateSectionBlocks(alternating, ['en'], { widthPx: 800, heightPx: 250 }, customMeasurer);
    expect(altPages).toHaveLength(2);
    expect(altPages[0].items.map((x) => x.block.speaker)).toEqual(['P', 'D']);
    expect(altPages[1].items.map((x) => x.block.speaker)).toEqual(['C']);
  });

  it('keeps headings attached to their following prayer block rather than stranding them at the bottom of a page', () => {
    const items = [
      makeBlock(0, 'c1', 'P', 'First prayer'),
      makeBlock(1, 'c1', null, 'Second Prayer Heading', 'heading'),
      makeBlock(2, 'c1', 'C', 'Body of second prayer')
    ];
    const fixedMeasurer = (_it: SectionBlockStreamItem, _c: string[], _w: number, showHeader: boolean) =>
      showHeader ? 120 : 80;

    // Height 210 fits block 0 (120) + heading 1 (80) + gap (14) = 214? Let's use 230 so heading alone would fit (214 <= 230),
    // but heading + verse 2 (214 + 14 + 120 = 348 > 230) pushes the heading cleanly to page 2 with its verse!
    const pages = paginateSectionBlocks(items, ['en'], { widthPx: 800, heightPx: 230 }, fixedMeasurer);
    expect(pages).toHaveLength(2);
    expect(pages[0].items.map((x) => x.index)).toEqual([0]);
    expect(pages[1].items.map((x) => x.index)).toEqual([1, 2]);
  });

  it('preserves reading position across viewport resizes via findPageIndexForBlock and findPageIndexForChunk', () => {
    const pages = paginateSectionBlocks(thanksgivingStream, ['en', 'cop', 'ar'], getViewportBudget('tablet-8'));
    const pageForBlock5 = findPageIndexForBlock(pages, 5);
    expect(pages[pageForBlock5].startBlockIndex).toBeLessThanOrEqual(5);
    expect(pages[pageForBlock5].endBlockIndex).toBeGreaterThanOrEqual(5);

    const pageForChunk3 = findPageIndexForChunk(pages, 'th-3');
    expect(pages[pageForChunk3].items.some((x) => x.sourceChunkId === 'th-3')).toBe(true);
  });
});
