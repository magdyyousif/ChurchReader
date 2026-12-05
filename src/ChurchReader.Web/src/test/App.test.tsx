import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';

vi.mock('../hooks/useLiveReader', () => ({
  useLiveReader: () => ({ state: null, readerCount: 0, status: 'connected' })
}));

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

  it('renders the admin controller view at /admin', () => {
    render(
      <MemoryRouter initialEntries={['/admin']}>
        <App />
      </MemoryRouter>
    );
    expect(screen.getByTestId('admin-shell')).toBeInTheDocument();
    expect(screen.getByText('Admin Controller')).toBeInTheDocument();
  });
});
