import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { adminApi, type AuthStatusResponse, type BookSummary } from '../api/adminApi';
import { PlaylistsPage } from '../pages/PlaylistsPage';

const auth: AuthStatusResponse = {
  authenticated: true,
  controllerId: 'ctrl-1',
  controllerName: 'Deacon iPad',
  isActiveController: true,
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Deacon iPad'
};

const books: BookSummary[] = [
  { id: 'euchologion', titleEn: 'The Holy Euchologion', bookType: 'Liturgical', canonicalOrder: 10 }
];

const sections = [
  { id: 'sec-thanksgiving', titleEn: 'Prayer of Thanksgiving', bookTitleEn: 'The Holy Euchologion' },
  { id: 'sec-incense-silent', titleEn: 'Prayer of Incense (Silent)', bookTitleEn: 'The Holy Euchologion' },
  { id: 'sec-psalm-150', titleEn: 'Psalm 150', bookTitleEn: 'The Holy Euchologion' }
];

describe('PlaylistsPage Service Order Builder', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('creates a playlist with added sections, skip toggles, and custom order', async () => {
    const createSpy = vi.spyOn(adminApi, 'createPlaylist').mockResolvedValue({
      playlist: { id: 'pl-sunday', name: 'Sunday Liturgy', createdAt: '2025-01-07T00:00:00Z' },
      items: []
    });

    render(
      <MemoryRouter>
        <PlaylistsPage
          initialAuth={auth}
          initialPlaylists={[]}
          initialBooks={books}
          initialAvailableSections={sections}
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.change(screen.getByTestId('playlist-name-input'), { target: { value: 'Sunday Liturgy' } });
    fireEvent.click(screen.getByTestId('add-section-sec-thanksgiving'));
    fireEvent.click(screen.getByTestId('add-section-sec-incense-silent'));
    fireEvent.click(screen.getByTestId('add-section-sec-psalm-150'));

    // Toggle middle section as Skipped
    fireEvent.click(screen.getByTestId('toggle-skip-1'));
    expect(screen.getByTestId('toggle-skip-1')).toHaveTextContent('Skipped');

    fireEvent.click(screen.getByTestId('save-playlist-btn'));

    await waitFor(() => {
      expect(createSpy).toHaveBeenCalledWith({
        id: null,
        name: 'Sunday Liturgy',
        description: null,
        items: [
          { sectionId: 'sec-thanksgiving', isSkipped: false },
          { sectionId: 'sec-incense-silent', isSkipped: true },
          { sectionId: 'sec-psalm-150', isSkipped: false }
        ]
      });
    });
  });
});
