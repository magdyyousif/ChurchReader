import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { adminApi, type AuthStatusResponse, type EditableChunkDto } from '../api/adminApi';
import { EditorPage } from '../pages/EditorPage';

const auth: AuthStatusResponse = {
  authenticated: true,
  controllerId: 'ctrl-1',
  controllerName: 'Editor iPad',
  isActiveController: true,
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Editor iPad'
};

const sampleChunk: EditableChunkDto = {
  id: 'euch-thanks-01',
  sectionId: 'sec-thanksgiving',
  canonicalOrder: 10,
  label: 'Opening',
  speakerRole: 'P',
  isInaudible: false,
  isSeasonal: false,
  columns: ['en', 'ar'],
  blocks: [
    { type: 'rubric', en: 'Priest aloud:', ar: 'جهراً:' },
    { type: 'verse', speaker: 'P', en: 'Let us give thanks', ar: 'فلنشكر' }
  ],
  hasNextChunkInSection: true
};

describe('EditorPage Content Editor', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('edits block text and triggers Save & Push Live, Split, and Merge', async () => {
    const updateSpy = vi.spyOn(adminApi, 'updateChunk').mockResolvedValue(sampleChunk);
    const splitSpy = vi.spyOn(adminApi, 'splitChunk').mockResolvedValue({
      firstChunk: { ...sampleChunk, blocks: [sampleChunk.blocks[0]] },
      secondChunk: { ...sampleChunk, id: 'euch-thanks-01-p2', blocks: [sampleChunk.blocks[1]] }
    });
    const mergeSpy = vi.spyOn(adminApi, 'mergeWithNextChunk').mockResolvedValue(sampleChunk);

    render(
      <MemoryRouter>
        <EditorPage
          initialAuth={auth}
          initialChunk={sampleChunk}
          initialBooks={[{ id: 'euchologion', titleEn: 'The Holy Euchologion', bookType: 'Liturgical', canonicalOrder: 10 }]}
          initialChunkList={[{ id: 'euch-thanks-01', label: 'Opening', sectionTitleEn: 'Prayer of Thanksgiving' }]}
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.change(screen.getByTestId('block-1-en'), { target: { value: 'Let us give thanks (fixed)' } });
    fireEvent.click(screen.getByTestId('save-push-chunk-btn'));

    await waitFor(() => expect(updateSpy).toHaveBeenCalledTimes(1));
    expect(updateSpy.mock.calls[0][1].pushLiveIfActive).toBe(true);
    expect(updateSpy.mock.calls[0][1].blocks[1].en).toBe('Let us give thanks (fixed)');

    // Split at block index 1
    fireEvent.click(screen.getByTestId('split-at-1'));
    await waitFor(() => expect(splitSpy).toHaveBeenCalledWith('euch-thanks-01', 1));

    // Merge with next
    fireEvent.click(screen.getByTestId('merge-next-btn'));
    await waitFor(() => expect(mergeSpy).toHaveBeenCalledWith('euch-thanks-01'));
  });

  it('saves and clears section commentary from the editor (CR-44)', async () => {
    const commentarySpy = vi.spyOn(adminApi, 'setSectionCommentary').mockResolvedValue({
      sectionId: 'sec-thanksgiving',
      commentaryEn: 'Historical note on Thanksgiving.',
      commentaryAr: 'شرح صلاة الشكر.'
    });

    render(
      <MemoryRouter>
        <EditorPage
          initialAuth={auth}
          initialChunk={sampleChunk}
          initialBooks={[{ id: 'euchologion', titleEn: 'The Holy Euchologion', bookType: 'Liturgical', canonicalOrder: 10 }]}
          initialChunkList={[{ id: 'euch-thanks-01', label: 'Opening', sectionTitleEn: 'Prayer of Thanksgiving' }]}
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.change(screen.getByTestId('section-commentary-en'), {
      target: { value: 'Historical note on Thanksgiving.' }
    });
    fireEvent.change(screen.getByTestId('section-commentary-ar'), {
      target: { value: 'شرح صلاة الشكر.' }
    });
    fireEvent.click(screen.getByTestId('save-section-commentary-btn'));

    await waitFor(() =>
      expect(commentarySpy).toHaveBeenCalledWith(
        'sec-thanksgiving',
        'Historical note on Thanksgiving.',
        'شرح صلاة الشكر.'
      )
    );
  });
});
