import { useCallback, useEffect, useState } from 'react';
import { adminApi, type AuthStatusResponse, type QuickPinItem } from '../api/adminApi';
import { AdminLoginScreen } from '../components/AdminLoginScreen';
import { AdminStatusBanner } from '../components/AdminStatusBanner';
import { LiveOperatingDeck } from '../components/LiveOperatingDeck';
import { useLiveReader } from '../hooks/useLiveReader';
import type { LiveStatePayload } from '../types/live';

interface AdminPageProps {
  initialAuth?: AuthStatusResponse | null;
  initialLiveState?: LiveStatePayload | null;
  initialQuickPins?: QuickPinItem[];
  disableNetwork?: boolean;
}

export function AdminPage({
  initialAuth = null,
  initialLiveState = null,
  initialQuickPins,
  disableNetwork = false
}: AdminPageProps) {
  const [auth, setAuth] = useState<AuthStatusResponse | null>(initialAuth);
  const [loadingAuth, setLoadingAuth] = useState(!disableNetwork && initialAuth === null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [quickPins, setQuickPins] = useState<QuickPinItem[]>(initialQuickPins ?? []);
  const [jumpHistory, setJumpHistory] = useState<string[]>([]);

  const refreshAuth = useCallback(async () => {
    if (disableNetwork) return;
    try {
      const me = await adminApi.getAuthStatus();
      setAuth(me);
    } catch {
      setAuth({ authenticated: false, isActiveController: false });
    } finally {
      setLoadingAuth(false);
    }
  }, [disableNetwork]);

  useEffect(() => {
    if (!disableNetwork && initialAuth === null) {
      void refreshAuth();
    }
  }, [disableNetwork, initialAuth, refreshAuth]);

  useEffect(() => {
    if (disableNetwork || initialQuickPins !== undefined || !auth?.authenticated) return;
    adminApi
      .getQuickPins()
      .then(setQuickPins)
      .catch(() => {});
  }, [disableNetwork, initialQuickPins, auth?.authenticated]);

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

  const runAction = async (fn: () => Promise<unknown>) => {
    setBusy(true);
    setNotice(null);
    try {
      await fn();
    } catch (err) {
      setNotice((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleTakeOver = () =>
    void runAction(async () => {
      const updated = await adminApi.takeOverControl();
      setAuth(updated);
    });

  const handleLogout = () =>
    void runAction(async () => {
      await adminApi.logout();
      setAuth({ authenticated: false, isActiveController: false });
    });

  const handleJumpToChunk = (targetChunkId: string) =>
    void runAction(async () => {
      const currentId = state?.chunk?.id;
      if (currentId && currentId !== targetChunkId) {
        setJumpHistory((prev) => [...prev.slice(-19), currentId]);
      }
      await adminApi.navigate(targetChunkId);
    });

  const handleJumpToSection = (sectionId: string) =>
    void runAction(async () => {
      const first = await adminApi.getSectionFirstChunk(sectionId);
      const currentId = state?.chunk?.id;
      if (currentId && currentId !== first.chunkId) {
        setJumpHistory((prev) => [...prev.slice(-19), currentId]);
      }
      await adminApi.navigate(first.chunkId);
    });

  const handleReturn = () => {
    if (jumpHistory.length === 0) return;
    const previousChunkId = jumpHistory[jumpHistory.length - 1];
    setJumpHistory((prev) => prev.slice(0, -1));
    void runAction(() => adminApi.navigate(previousChunkId));
  };

  const handleToggleMode = () => {
    const nextMode = state?.mode === 'Standby' ? 'Reading' : 'Standby';
    void runAction(() => adminApi.setMode(nextMode));
  };

  const handleToggleTheme = () => {
    const nextTheme = state?.theme === 'warm-light' ? 'warm-dark' : 'warm-light';
    void runAction(() => adminApi.setTheme(nextTheme));
  };

  const handleOverrideVariable = (key: string, optionId: string | null) => {
    const nextOverrides: Record<string, string> = { ...(state?.variableOverrides ?? {}) };
    if (optionId) {
      nextOverrides[key] = optionId;
    } else {
      delete nextOverrides[key];
    }
    void runAction(() => adminApi.setVariableOverrides(nextOverrides));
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

        <LiveOperatingDeck
          state={state}
          canControl={canControl}
          busy={busy}
          quickPins={quickPins}
          jumpBackCount={jumpHistory.length}
          onPrev={() => void runAction(() => adminApi.prev())}
          onNext={() => void runAction(() => adminApi.next())}
          onReturn={handleReturn}
          onJumpToChunk={handleJumpToChunk}
          onJumpToSection={handleJumpToSection}
          onToggleMode={handleToggleMode}
          onToggleTheme={handleToggleTheme}
          onOverrideVariable={handleOverrideVariable}
        />
      </main>
    </div>
  );
}
