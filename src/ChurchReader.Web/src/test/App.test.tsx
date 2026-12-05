import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';

vi.mock('../hooks/useLiveReader', () => ({
  useLiveReader: () => ({ state: null, readerCount: 0, status: 'connected' })
}));

vi.mock('../api/adminApi', async (orig) => {
  const actual = await orig<typeof import('../api/adminApi')>();
  return {
    ...actual,
    adminApi: {
      ...actual.adminApi,
      getAuthStatus: vi.fn().mockResolvedValue({ authenticated: false, isActiveController: false })
    }
  };
});

import { App } from '../App';

describe('App routing shell', () => {
  it('renders the congregation reader view at /', () => {
    render(
      <MemoryRouter initialEntries={['/']}>
        <App />
      </MemoryRouter>
    );
    expect(screen.getByTestId('reader-root')).toBeInTheDocument();
  });

  it('renders the admin login screen at /admin when unauthenticated', async () => {
    render(
      <MemoryRouter initialEntries={['/admin']}>
        <App />
      </MemoryRouter>
    );
    await waitFor(() => {
      expect(screen.getByTestId('admin-login-screen')).toBeInTheDocument();
    });
  });
});
