import { useState } from 'react';
import { adminApi, type AuthStatusResponse } from '../api/adminApi';

const DEVICE_NAME_KEY = 'churchreader:deviceName';

function loadDeviceName(): string {
  try {
    return window.localStorage.getItem(DEVICE_NAME_KEY) || 'Controller Device';
  } catch {
    return 'Controller Device';
  }
}

interface AdminLoginScreenProps {
  onLoggedIn: (status: AuthStatusResponse) => void;
}

export function AdminLoginScreen({ onLoggedIn }: AdminLoginScreenProps) {
  const [deviceName, setDeviceName] = useState<string>(() => loadDeviceName());
  const [pin, setPin] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const appendDigit = (digit: string) => {
    setError(null);
    setPin((prev) => (prev.length < 8 ? prev + digit : prev));
  };

  const handleSubmit = async (e?: React.FormEvent) => {
    e?.preventDefault();
    if (!pin.trim() || submitting) return;
    setSubmitting(true);
    setError(null);
    try {
      const cleanName = deviceName.trim() || 'Controller Device';
      try {
        window.localStorage.setItem(DEVICE_NAME_KEY, cleanName);
      } catch {
        // ignore storage errors
      }
      const status = await adminApi.login(pin, cleanName);
      onLoggedIn(status);
    } catch (err) {
      const e2 = err as Error & { status?: number };
      if (e2.status === 429) {
        setError('Too many failed attempts. Please wait a minute and try again.');
      } else {
        setError('Invalid PIN. Please try again.');
      }
      setPin('');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <main className="cr-admin-login-wrap" data-testid="admin-login-screen">
      <form className="cr-admin-login-card" onSubmit={handleSubmit}>
        <img src="/icons/church-cross.svg" alt="" className="cr-login-icon" />
        <p className="cr-eyebrow">ChurchReader</p>
        <h1 className="cr-login-title">Admin Controller</h1>

        <label className="cr-field">
          <span>Device Name</span>
          <input
            type="text"
            value={deviceName}
            onChange={(e) => setDeviceName(e.target.value)}
            placeholder="e.g. Deacon Mark's iPad"
            maxLength={48}
            data-testid="device-name-input"
          />
        </label>

        <label className="cr-field">
          <span>Admin PIN</span>
          <input
            type="password"
            inputMode="numeric"
            value={pin}
            onChange={(e) => {
              setError(null);
              setPin(e.target.value.replace(/\D/g, '').slice(0, 8));
            }}
            placeholder="Enter PIN"
            autoComplete="one-time-code"
            data-testid="pin-input"
          />
        </label>

        <div className="cr-keypad" role="group" aria-label="PIN Keypad">
          {['1', '2', '3', '4', '5', '6', '7', '8', '9', 'Clear', '0', '⌫'].map((key) => (
            <button
              key={key}
              type="button"
              className="cr-keypad-btn"
              onClick={() => {
                if (key === 'Clear') {
                  setPin('');
                  setError(null);
                } else if (key === '⌫') {
                  setPin((p) => p.slice(0, -1));
                } else {
                  appendDigit(key);
                }
              }}
            >
              {key}
            </button>
          ))}
        </div>

        {error && (
          <p className="cr-error-banner" role="alert" data-testid="login-error">
            {error}
          </p>
        )}

        <button
          type="submit"
          className="cr-btn cr-btn-primary cr-btn-block"
          disabled={!pin || submitting}
          data-testid="login-submit"
        >
          {submitting ? 'Signing in…' : 'Sign In'}
        </button>
      </form>
    </main>
  );
}
