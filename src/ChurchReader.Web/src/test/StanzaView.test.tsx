import { render, screen } from '@testing-library/react';
import { StanzaView } from '../components/StanzaView';
import type { ResolvedChunkPayload } from '../types/live';

function makeChunk(blocks: ResolvedChunkPayload['blocks']): ResolvedChunkPayload {
  return {
    id: 'test-chunk',
    sectionId: 'sec-1',
    canonicalOrder: 10,
    speakerRole: 'C',
    isInaudible: false,
    isSeasonal: false,
    columns: ['en'],
    blocks,
    resolvedTokens: []
  };
}

describe('StanzaView speaker header deduplication (CR-41)', () => {
  it('displays the speaker label only once when consecutive blocks share the same speaker', () => {
    render(
      <StanzaView
        chunk={makeChunk([
          { type: 'verse', speaker: 'C', en: 'First congregation verse.' },
          { type: 'verse', speaker: 'C', en: 'Second congregation verse.' },
          { type: 'verse', speaker: 'C', en: 'Third congregation verse.' }
        ])}
      />
    );

    const headers = screen.getAllByTestId('speaker-header-row');
    expect(headers).toHaveLength(1);
    expect(headers[0]).toHaveTextContent('Congregation');
  });

  it('displays speaker headers whenever the speaker alternates across dialogue blocks', () => {
    render(
      <StanzaView
        chunk={makeChunk([
          { type: 'verse', speaker: 'P', en: 'Let us pray.' },
          { type: 'verse', speaker: 'D', en: 'Stand up for prayer.' },
          { type: 'verse', speaker: 'P', en: 'Peace be with you all.' },
          { type: 'verse', speaker: 'C', en: 'And with your spirit.' },
          { type: 'verse', speaker: 'C', en: 'Amen.' }
        ])}
      />
    );

    const headers = screen.getAllByTestId('speaker-header-row');
    expect(headers).toHaveLength(4);
    expect(headers[0]).toHaveTextContent('Priest');
    expect(headers[1]).toHaveTextContent('Deacon');
    expect(headers[2]).toHaveTextContent('Priest');
    expect(headers[3]).toHaveTextContent('Congregation');
  });
});
