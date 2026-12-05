import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import { adminApi, type AuthStatusResponse, type ChurchProfileEntry } from '../api/adminApi';
import { SettingsPage } from '../pages/SettingsPage';

const auth: AuthStatusResponse = {
  authenticated: true,
  controllerId: 'ctrl-1',
  controllerName: 'Admin iPad',
  isActiveController: true,
  activeControllerId: 'ctrl-1',
  activeControllerName: 'Admin iPad'
};

const sampleProfile: ChurchProfileEntry[] = [
  { key: 'PopeName', valueEn: 'Pope Abba Tawadros II', valueCop: 'Ⲡⲁⲡⲁ Ⲁⲃⲃⲁ Ⲑⲉⲟ̀ⲇⲱⲣⲟⲥ', valueAr: 'البابا تواضروس' },
  { key: 'BishopName', valueEn: 'Bishop Abba (...)', valueCop: '', valueAr: '' }
];

describe('SettingsPage Clergy Profile & JSON Backup', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('updates BishopName in clergy profile and saves live', async () => {
    const updateSpy = vi.spyOn(adminApi, 'updateProfile').mockImplementation(async (entries) => entries);

    render(
      <MemoryRouter>
        <SettingsPage
          initialAuth={auth}
          initialProfile={sampleProfile}
          initialVariables={[]}
          disableNetwork
        />
      </MemoryRouter>
    );

    fireEvent.change(screen.getByTestId('profile-BishopName-en'), { target: { value: 'Bishop Abba David' } });
    fireEvent.click(screen.getByTestId('save-profile-btn'));

    await waitFor(() => expect(updateSpy).toHaveBeenCalledTimes(1));
    expect(updateSpy.mock.calls[0][0].find((e) => e.key === 'BishopName')?.valueEn).toBe('Bishop Abba David');
    expect(screen.getByTestId('settings-message')).toHaveTextContent('pushed live');
  });
});
