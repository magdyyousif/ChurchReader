import { useCallback, useEffect, useState } from 'react';
import { adminApi, type AuthStatusResponse } from '../api/adminApi';
import { AdminLoginScreen } from '../components/AdminLoginScreen';
import { AdminStatusBanner } from '../components/AdminStatusBanner';
import { StanzaView } from '../components/StanzaView';
import { useLiveReader } from '../hooks/useLiveReader';
import type { LiveStatePayload } from '../types/live';

interface AdminPageProps {
  initialAuth?: AuthStatusResponse | null;
  initialLiveState?: LiveStatePayload | null;
  disableNetwork?: boolean;
}

export function AdminPage({
  initialAuth = null,
  initialLiveState = null,
  disableNetwork = false
}: AdminPageProps) {
  const [auth, setAuth] = useState<AuthStatusResponse | null>(initialAuth);
  const [loadingAuth, setLoadingAuth] = useState(!disableNetwork && initialAuth === null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);

  const refreshAuth = useCallback(async () => {
    if (disableNetwork) return;
    try {
      const me = await adminApi.getAuthStatus();
      setAuth(me);
    } catch {
      setAuth({
        authenticated: false,
        isActiveController: false
      });
    } finally {
      setLoadingAuth(false);
    }
  }, [disableNetwork]);

  useEffect(() => {
    if (!disableNetwork && initialAuth === null) {
      void refreshAuth();
    }
  }, [disableNetwork, initialAuth, refreshAuth]);

  const { state, readerCount, status } = useLiveReader({
    role: 'admin',
    initialState: initialLiveState,
    disableNetwork,
    onControlTransferred: (ev) => {
      setAuth((prev) => {
        if (!prev) return prev;
        const nowActive = Boolean(prev.controllerId && ev.newControllerId === prev.controllerId);
        if (!nowActive && prev.isActiveController && ev.newControllerName) {
          setNotice(`Control was taken over by ${ev.newControllerName}. You are now in Observe Mode.`);
        }
        return {
          ...prev,
          isActiveController: nowActive,
          activeControllerId: ev.newControllerId,
          activeControllerName: ev.newControllerName
        };
      });
    }
  });

  // Keep auth activeController in sync when LiveStatePayload updates
  useEffect(() => {
    if (!state) return;
    setAuth((prev) => {
      if (!prev || !prev.authenticated) return prev;
      const isNowActive = Boolean(prev.controllerId && state.activeControllerId === prev.controllerId);
      if (
        prev.isActiveController === isNowActive &&
        prev.activeControllerId === state.activeControllerId &&
        prev.activeControllerName === state.activeControllerName
      ) {
        return prev;
      }
      return {
        ...prev,
        isActiveController: isNowActive,
        activeControllerId: state.activeControllerId,
        activeControllerName: state.activeControllerName
      };
    });
  }, [state]);

  const handleTakeOver = async () => {
    setBusy(true);
    setNotice(null);
    try {
      const updated = await adminApi.takeOverControl();
      setAuth(updated);
    } catch (err) {
      setNotice((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleLogout = async () => {
    setBusy(true);
    try {
      await adminApi.logout();
      setAuth({ authenticated: false, isActiveController: false });
    } finally {
      setBusy(false);
    }
  };

  if (loadingAuth) {
    return (
      <main className="cr-shell">
        <p className="cr-muted">Checking admin session…</p>
      </main>
    );
  }

  if (!auth?.authenticated) {
    return <AdminLoginScreen onLoggedIn={(s) => setAuth(s)} />;
  }

  const canControl = auth.isActiveController;

  return (
    <div className="cr-admin-root" data-testid="admin-workspace">
      <AdminStatusBanner
        auth={auth}
        readerCount={readerCount}
        connectionStatus={status}
        busy={busy}
        onTakeOver={handleTakeOver}
        onLogout={handleLogout}
      />

      {notice && (
        <div className="cr-admin-notice" role="status" data-testid="admin-notice">
          <span>{notice}</span>
          <button type="button" className="cr-btn-link" onClick={() => setNotice(null)}>
            Dismiss
          </button>
        </div>
      )}

      <main className="cr-admin-main">
        {!canControl && (
          <div className="cr-observe-callout" data-testid="observe-mode-callout">
            Live controls are locked while <strong>{auth.activeControllerName || 'another admin'}</strong> leads the
            service. Tap <strong>Take Over Control</strong> above to lead from this device.
          </div>
        )}

        <section className="cr-live-preview-panel" aria-label="Currently live on tablets">
          <div className="cr-panel-header">
            <span className="cr-eyebrow">Live On Tablets</span>
            <span className="cr-muted">
              {state?.mode === 'Standby' ? 'Standby Mode' : state?.bookTitle?.en || 'No stanza selected'}
            </span>
          </div>
          {state?.chunk ? (
            <StanzaView chunk={state.chunk} compact />
          ) : (
            <p className="cr-muted">Waiting for active prayer stanza…</p>
          )}
        </section>

        <div className="cr-quick-step-bar">
          <button
            type="button"
            className="cr-btn cr-btn-nav"
            disabled={!canControl || !state?.prevChunkId || busy}
            onClick={() => void adminApi.prev()}
            data-testid="nav-prev-btn"
          >
            ← Previous
          </button>
          <button
            type="button"
            className="cr-btn cr-btn-nav cr-btn-primary"
            disabled={!canControl || !state?.nextChunkId || busy}
            onClick={() => void adminApi.next()}
            data-testid="nav-next-btn"
          >
            Next →
          </button>
        </div>
      </main>
    </div>
  );
}
