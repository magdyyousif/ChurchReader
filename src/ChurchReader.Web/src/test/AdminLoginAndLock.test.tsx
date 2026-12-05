import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { adminApi, type AuthStatusResponse } from '../api/adminApi';
import { AdminPage } from '../pages/AdminPage';
import type { LiveStatePayload } from '../types/live';

function makeLiveState(overrides: Partial<LiveStatePayload> = {}): LiveStatePayload {
  return {
    revision: 5,
    mode: 'Reading',
    theme: 'warm-dark',
    churchTitle: { en: 'ChurchReader' },
    useVespersNextDay: false,
    variableOverrides: {},
    liturgicalDay: {
      gregorianDate: '2025-01-07',
      effectiveGregorianDate: '2025-01-07',
      useVespersNextDay: false,
      copticDate: {
        year: 1741,
        month: 4,
        day: 29,
        monthNameEn: 'Kiahk',
        monthNameAr: 'كيهك',
        monthNameCop: 'Ⲭⲟⲓⲁⲕ',
        mmDd: '04-29',
        isoKey: '1741-04-29',
        formattedEn: '29 Kiahk 1741',
        formattedAr: '29 كيهك 1741'
      },
      dayOfWeek: 'Tuesday',
      tune: 'Adam',
      agriculturalPeriod: 'SeedsAndHerbs',
      is29thCommemoration: true,
      paschaDate: '2025-04-20',
      paschaOffset: -103,
      primarySeason: 'NativityFeast',
      activeSeasons: ['NativityFeast']
    },
    bookId: 'euchologion',
    bookTitle: { en: 'The Holy Euchologion' },
    sectionBreadcrumb: [{ en: 'Prayer of Thanksgiving' }],
    chunk: {
      id: 'c-2',
      sectionId: 'sec-1',
      canonicalOrder: 20,
      speakerRole: 'C',
      isInaudible: false,
      isSeasonal: false,
      columns: ['en'],
      blocks: [{ type: 'verse', speaker: 'C', en: 'Lord have mercy' }],
      resolvedTokens: []
    },
    prevChunkId: 'c-1',
    nextChunkId: 'c-3',
    activeControllerId: 'ctrl-a',
    activeControllerName: "Deacon Mark's iPad",
    connectedReaderCount: 42,
    updatedAt: '2025-01-07T08:00:00Z',
    ...overrides
  };
}

describe('AdminLoginScreen and Controller Lock Banner', () => {
  beforeEach(() => {
    window.localStorage.clear();
    vi.restoreAllMocks();
  });

  it('logs in via PIN keypad, saves device name, and opens Admin workspace', async () => {
    const loginSpy = vi.spyOn(adminApi, 'login').mockResolvedValue({
      authenticated: true,
      controllerId: 'ctrl-1',
      controllerName: "Fr. John's Phone",
      isActiveController: true,
      activeControllerId: 'ctrl-1',
      activeControllerName: "Fr. John's Phone"
    });

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={{ authenticated: false, isActiveController: false }}
          initialLiveState={makeLiveState({ activeControllerId: 'ctrl-1', activeControllerName: "Fr. John's Phone" })}
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.change(screen.getByTestId('device-name-input'), { target: { value: "Fr. John's Phone" } });
    fireEvent.click(screen.getByRole('button', { name: '1' }));
    fireEvent.click(screen.getByRole('button', { name: '2' }));
    fireEvent.click(screen.getByRole('button', { name: '3' }));
    fireEvent.click(screen.getByRole('button', { name: '4' }));
    fireEvent.click(screen.getByTestId('login-submit'));

    await waitFor(() => {
      expect(screen.getByTestId('admin-workspace')).toBeInTheDocument();
    });

    expect(loginSpy).toHaveBeenCalledWith('1234', "Fr. John's Phone");
    expect(window.localStorage.getItem('churchreader:deviceName')).toBe("Fr. John's Phone");
    expect(screen.getByTestId('controller-mode-pill')).toHaveTextContent('Active Controller');
    expect(screen.getByTestId('tablet-count')).toHaveTextContent('42 tablets');
  });

  it('locks navigation controls in Observe Mode and unlocks after Take Over Control', async () => {
    const observeAuth: AuthStatusResponse = {
      authenticated: true,
      controllerId: 'ctrl-b',
      controllerName: "Deacon Paul's Phone",
      isActiveController: false,
      activeControllerId: 'ctrl-a',
      activeControllerName: "Deacon Mark's iPad"
    };

    const takeOverSpy = vi.spyOn(adminApi, 'takeOverControl').mockResolvedValue({
      authenticated: true,
      controllerId: 'ctrl-b',
      controllerName: "Deacon Paul's Phone",
      isActiveController: true,
      activeControllerId: 'ctrl-b',
      activeControllerName: "Deacon Paul's Phone"
    });

    render(
      <MemoryRouter>
        <AdminPage
          initialAuth={observeAuth}
          initialLiveState={makeLiveState()}
          disableNetwork
        />
      </MemoryRouter>
    );

    expect(screen.getByTestId('controller-mode-pill')).toHaveTextContent('Observe Mode');
    expect(screen.getByTestId('active-controller-name')).toHaveTextContent("Controlled by: Deacon Mark's iPad");
    expect(screen.getByTestId('observe-mode-callout')).toBeInTheDocument();
    expect(screen.getByTestId('nav-prev-btn')).toBeDisabled();
    expect(screen.getByTestId('nav-next-btn')).toBeDisabled();

    fireEvent.click(screen.getByTestId('take-over-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('controller-mode-pill')).toHaveTextContent('Active Controller');
    });

    expect(takeOverSpy).toHaveBeenCalledTimes(1);
    expect(screen.queryByTestId('observe-mode-callout')).not.toBeInTheDocument();
    expect(screen.getByTestId('nav-prev-btn')).toBeEnabled();
    expect(screen.getByTestId('nav-next-btn')).toBeEnabled();
  });
});
