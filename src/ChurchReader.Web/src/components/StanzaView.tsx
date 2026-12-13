import type { ChunkBlock, ResolvedChunkPayload } from '../types/live';

interface StanzaViewProps {
  chunk: ResolvedChunkPayload;
  compact?: boolean;
  hideInstructions?: boolean;
}

const SPEAKER_LABELS: Record<string, string> = {
  P: 'Priest',
  D: 'Deacon',
  C: 'Congregation',
  R: 'Reader',
  'D/C': 'Deacon & People'
};

function getNormalizedColumns(chunk: ResolvedChunkPayload): ('en' | 'cop' | 'ar')[] {
  const valid = chunk.columns
    .map((c) => c.toLowerCase())
    .filter((c): c is 'en' | 'cop' | 'ar' => c === 'en' || c === 'cop' || c === 'ar');

  return valid.length > 0 ? valid : ['en'];
}

function getBlockText(block: ChunkBlock, col: 'en' | 'cop' | 'ar'): string | null | undefined {
  if (col === 'en') return block.en;
  if (col === 'cop') return block.cop || block.el;
  return block.ar;
}

export function StanzaView({ chunk, compact = false, hideInstructions = false }: StanzaViewProps) {
  const columns = getNormalizedColumns(chunk);
  const colClass = `cr-cols-${columns.length}`;
  const visibleBlocks = hideInstructions
    ? chunk.blocks.filter((b) => b.type !== 'rubric' && b.type !== 'cross_ref')
    : chunk.blocks;

  let lastSpeakerKey: string | null = null;

  return (
    <article
      className={`cr-stanza ${chunk.isInaudible ? 'cr-inaudible' : ''} ${compact ? 'cr-stanza-compact' : ''}`}
      data-testid="stanza-view"
      data-columns={columns.join(',')}
    >
      {visibleBlocks.map((block, index) => {
        const isRubric = block.type === 'rubric' || block.type === 'cross_ref';
        const isHeading = block.type === 'heading' || block.type === 'subheading';
        const isBlockInaudible = Boolean(block.isInaudible || chunk.isInaudible);
        const speakerCode = block.speaker && block.speaker !== 'None' ? block.speaker : null;

        let showSpeakerRow = false;
        if (isHeading) {
          lastSpeakerKey = null;
        } else if (!isRubric && speakerCode) {
          const key = `${speakerCode}:${isBlockInaudible ? 'silent' : 'audible'}`;
          showSpeakerRow = key !== lastSpeakerKey;
          lastSpeakerKey = key;
        }

        // Render single-language instructions/headings full-width so they don't squeeze into 1/3 column
        const activeColsForBlock = isRubric || isHeading
          ? columns.filter((c) => Boolean(getBlockText(block, c)))
          : columns;
        const renderCols = activeColsForBlock.length > 0 ? activeColsForBlock : columns;
        const blockColClass = `cr-cols-${renderCols.length}`;

        return (
          <section
            key={`${chunk.id}-blk-${index}`}
            className={[
              'cr-block',
              `cr-block-${block.type}`,
              isBlockInaudible && !isRubric ? 'cr-block-inaudible' : ''
            ]
              .filter(Boolean)
              .join(' ')}
            data-block-type={block.type}
          >
            {showSpeakerRow && speakerCode && (
              <div className="cr-speaker-row" data-testid="speaker-header-row">
                <span className={`cr-speaker-badge cr-speaker-${speakerCode.replace('/', '-').toLowerCase()}`}>
                  {speakerCode}
                </span>
                <span className="cr-speaker-label">
                  {SPEAKER_LABELS[speakerCode] ?? speakerCode}
                </span>
                {isBlockInaudible && <span className="cr-inaudible-tag">Silent</span>}
              </div>
            )}

            <div className={`cr-columns ${blockColClass || colClass}`}>
              {renderCols.map((col) => {
                const text = getBlockText(block, col);
                const isArabic = col === 'ar';
                const isCoptic = col === 'cop';

                return (
                  <div
                    key={col}
                    dir={isArabic ? 'rtl' : 'ltr'}
                    lang={isArabic ? 'ar' : isCoptic ? 'cop' : 'en'}
                    className={[
                      'cr-cell',
                      `cr-lang-${col}`,
                      isRubric ? 'cr-text-rubric' : '',
                      isHeading ? 'cr-text-heading' : ''
                    ]
                      .filter(Boolean)
                      .join(' ')}
                  >
                    {text ?? ''}
                  </div>
                );
              })}
            </div>
          </section>
        );
      })}
    </article>
  );
}
