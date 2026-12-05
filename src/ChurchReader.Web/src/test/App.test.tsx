import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { App } from '../App';

describe('App routing shell', () => {
  it('renders the congregation reader view at /', () => {
    render(
      <MemoryRouter initialEntries={['/']}>
        <App />
      </MemoryRouter>
    );
    expect(screen.getByTestId('reader-shell')).toBeInTheDocument();
    expect(screen.getByText('Congregation Reader')).toBeInTheDocument();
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
