import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  adminApi,
  type AuthStatusResponse,
  type ChurchProfileEntry,
  type VariableResolvedSummary
} from '../api/adminApi';
import { AdminLoginScreen } from '../components/AdminLoginScreen';
import { AdminStatusBanner } from '../components/AdminStatusBanner';
import { useLiveReader } from '../hooks/useLiveReader';

interface SettingsPageProps {
  initialAuth?: AuthStatusResponse | null;
  initialProfile?: ChurchProfileEntry[];
  initialVariables?: VariableResolvedSummary[];
  disableNetwork?: boolean;
}

const DEFAULT_PROFILE_KEYS = ['PopeName', 'BishopName', 'ChurchTitle'];

export function SettingsPage({
  initialAuth = null,
  initialProfile,
  initialVariables,
  disableNetwork = false
}: SettingsPageProps) {
  const [auth, setAuth] = useState<AuthStatusResponse | null>(initialAuth);
  const [loadingAuth, setLoadingAuth] = useState(!disableNetwork && initialAuth === null);
  const [profile, setProfile] = useState<ChurchProfileEntry[]>(initialProfile ?? []);
  const [variables, setVariables] = useState<VariableResolvedSummary[]>(initialVariables ?? []);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const { state, readerCount, status } = useLiveReader({ role: 'admin', disableNetwork });
  const showSilentPrayers = Boolean(state?.showSilentPrayers);
  const showInstructions = Boolean(state?.showInstructions);

  const handleToggleSilentPrayers = async (checked: boolean) => {
    setBusy(true);
    setMessage(null);
    try {
      await adminApi.setShowSilentPrayers(checked);
      setMessage(
        checked
          ? 'Silent (inaudible) prayers will now be included when pressing Next/Previous.'
          : 'Silent (inaudible) prayers will now be skipped automatically when pressing Next/Previous.'
      );
    } catch (err) {
      setMessage((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleToggleInstructions = async (checked: boolean) => {
    setBusy(true);
    setMessage(null);
    try {
      await adminApi.setShowInstructions(checked);
      setMessage(
        checked
          ? 'Liturgical instructions (rubrics) will now be displayed on congregation tablets.'
          : 'Liturgical instructions (rubrics) are now hidden on congregation tablets and instruction-only chunks will be skipped.'
      );
    } catch (err) {
      setMessage((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  useEffect(() => {
    if (disableNetwork || initialAuth !== null) return;
    adminApi
      .getAuthStatus()
      .then(setAuth)
      .catch(() => setAuth({ authenticated: false, isActiveController: false }))
      .finally(() => setLoadingAuth(false));
  }, [disableNetwork, initialAuth]);

  useEffect(() => {
    if (disableNetwork || !auth?.authenticated) return;
    if (initialProfile === undefined) {
      adminApi
        .getProfile()
        .then((entries) => {
          const map = new Map(entries.map((e) => [e.key, e]));
          for (const key of DEFAULT_PROFILE_KEYS) {
            if (!map.has(key)) map.set(key, { key, valueEn: '', valueCop: '', valueAr: '' });
          }
          setProfile([...map.values()]);
        })
        .catch(() => {});
    }
    if (initialVariables === undefined) {
      adminApi
        .getVariables()
        .then((res) => setVariables(res.variables.filter((v) => v.availableOptions.length > 0)))
        .catch(() => {});
    }
  }, [disableNetwork, auth?.authenticated, initialProfile, initialVariables]);

  const updateProfileField = (key: string, field: 'valueEn' | 'valueCop' | 'valueAr', value: string) => {
    setProfile((prev) => prev.map((e) => (e.key === key ? { ...e, [field]: value } : e)));
  };

  const handleSaveProfile = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setMessage(null);
    try {
      const saved = await adminApi.updateProfile(profile);
      setProfile(saved);
      setMessage('Clergy & church profile saved and pushed live to tablets.');
    } catch (err) {
      setMessage((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleExportLibrary = async () => {
    setBusy(true);
    setMessage(null);
    try {
      const backup = await adminApi.exportLibrary();
      const blob = new Blob([JSON.stringify(backup, null, 2)], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `churchreader-backup-${new Date().toISOString().slice(0, 10)}.json`;
      a.click();
      URL.revokeObjectURL(url);
      setMessage('Downloaded full JSON library backup.');
    } catch (err) {
      setMessage((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleImportFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    setBusy(true);
    setMessage(null);
    try {
      const raw = await file.text();
      const parsed = JSON.parse(raw) as Record<string, unknown>;
      if (Array.isArray(parsed.books)) {
        const res = await adminApi.importLibrary(parsed);
        setMessage(`Imported full library backup (${res.bookCount} books).`);
      } else if (parsed.book) {
        const res = await adminApi.importBook(parsed);
        setMessage(`Imported book "${res.bookId}" cleanly.`);
      } else {
        setMessage('Unrecognized JSON format. Expected Book Package or Library Backup JSON.');
      }
    } catch (err) {
      setMessage(`Import failed: ${(err as Error).message}`);
    } finally {
      setBusy(false);
      e.target.value = '';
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
    return <AdminLoginScreen onLoggedIn={setAuth} />;
  }

  return (
    <div className="cr-admin-root" data-testid="settings-page">
      <AdminStatusBanner
        auth={auth}
        readerCount={readerCount}
        connectionStatus={status}
        busy={busy}
        onTakeOver={() => void adminApi.takeOverControl().then(setAuth)}
        onLogout={() => void adminApi.logout().then(() => setAuth({ authenticated: false, isActiveController: false }))}
      />

      <div className="cr-subpage-header">
        <div className="cr-subpage-title-row">
          <h1>Church Profile, Seasonal Variables &amp; Backup</h1>
          <Link to="/admin" className="cr-btn cr-btn-sm">
            ← Back to Live Deck
          </Link>
        </div>
        {message && (
          <p className="cr-admin-notice" role="status" data-testid="settings-message">
            {message}
          </p>
        )}
      </div>

      <main className="cr-admin-main">
        {/* Live Playback Settings */}
        <section className="cr-panel-box">
          <div className="cr-panel-header">
            <div>
              <span className="cr-eyebrow">Live Playback Settings</span>
              <p className="cr-muted cr-modal-sub">
                Control how the Next / Previous buttons step through silent priest prayers.
              </p>
            </div>
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.65rem' }}>
            <label
              className="cr-checkbox-inline"
              style={{ display: 'flex', gap: '0.6rem', alignItems: 'center', cursor: 'pointer' }}
            >
              <input
                type="checkbox"
                checked={showSilentPrayers}
                disabled={busy || !auth.isActiveController}
                onChange={(e) => void handleToggleSilentPrayers(e.target.checked)}
                data-testid="settings-show-silent-prayers"
              />
              <span>
                <strong>Display silent (inaudible) prayers</strong> when stepping with Next / Previous
                {!auth.isActiveController && ' (Take Over Control to change)'}
              </span>
            </label>

            <label
              className="cr-checkbox-inline"
              style={{ display: 'flex', gap: '0.6rem', alignItems: 'center', cursor: 'pointer' }}
            >
              <input
                type="checkbox"
                checked={showInstructions}
                disabled={busy || !auth.isActiveController}
                onChange={(e) => void handleToggleInstructions(e.target.checked)}
                data-testid="settings-show-instructions"
              />
              <span>
                <strong>Display liturgical instructions (rubrics)</strong> on congregation tablets
                {!auth.isActiveController && ' (Take Over Control to change)'}
              </span>
            </label>
          </div>
        </section>

        {/* Clergy & Church Profile */}
        <section className="cr-panel-box">
          <form onSubmit={handleSaveProfile} className="cr-editor-form">
            <div className="cr-panel-header">
              <div>
                <span className="cr-eyebrow">Church &amp; Clergy Profile</span>
                <p className="cr-muted cr-modal-sub">
                  Substitutes automatically into <code>{'{{PopeName}}'}</code>, <code>{'{{BishopName}}'}</code>, and Standby screen.
                </p>
              </div>
              <button type="submit" className="cr-btn cr-btn-sm cr-btn-primary" disabled={busy} data-testid="save-profile-btn">
                Save &amp; Update Live
              </button>
            </div>

            {profile.map((entry) => (
              <div key={entry.key} className="cr-editor-block-card" data-testid={`profile-row-${entry.key}`}>
                <strong>{entry.key}</strong>
                <div className="cr-editor-langs">
                  <label className="cr-field">
                    <span>English</span>
                    <input
                      type="text"
                      value={entry.valueEn ?? ''}
                      onChange={(e) => updateProfileField(entry.key, 'valueEn', e.target.value)}
                      data-testid={`profile-${entry.key}-en`}
                    />
                  </label>
                  <label className="cr-field">
                    <span>Coptic (Unicode)</span>
                    <input
                      type="text"
                      className="cr-input-coptic"
                      value={entry.valueCop ?? ''}
                      onChange={(e) => updateProfileField(entry.key, 'valueCop', e.target.value)}
                      data-testid={`profile-${entry.key}-cop`}
                    />
                  </label>
                  <label className="cr-field">
                    <span>Arabic (RTL)</span>
                    <input
                      type="text"
                      dir="rtl"
                      className="cr-input-arabic"
                      value={entry.valueAr ?? ''}
                      onChange={(e) => updateProfileField(entry.key, 'valueAr', e.target.value)}
                      data-testid={`profile-${entry.key}-ar`}
                    />
                  </label>
                </div>
              </div>
            ))}
          </form>
        </section>

        {/* Seasonal Variable Table */}
        <section className="cr-panel-box">
          <span className="cr-eyebrow">Dynamic Seasonal Substitution Tables</span>
          {variables.length === 0 ? (
            <p className="cr-muted">No seasonal substitution variables loaded yet.</p>
          ) : (
            variables.map((v) => (
              <div key={v.key} className="cr-editor-block-card">
                <div className="cr-panel-header">
                  <strong>{`{{${v.key}}}`}</strong>
                  <span className="cr-cal-pill cr-cal-season">Active today: {v.valueEn}</span>
                </div>
                <div className="cr-var-table">
                  {v.availableOptions.map((opt) => (
                    <div key={opt.id} className="cr-var-row">
                      <span>{opt.valueEn}</span>
                      <span className="cr-input-coptic">{opt.valueCop}</span>
                      <span dir="rtl" className="cr-input-arabic">
                        {opt.valueAr}
                      </span>
                    </div>
                  ))}
                </div>
              </div>
            ))
          )}
        </section>

        {/* JSON Backup & Import */}
        <section className="cr-panel-box">
          <span className="cr-eyebrow">JSON Library Backup &amp; Book Import</span>
          <div className="cr-toolbar">
            <button
              type="button"
              className="cr-btn cr-btn-primary"
              disabled={busy}
              onClick={() => void handleExportLibrary()}
              data-testid="export-library-btn"
            >
              ⬇ Export Full Library Backup (.json)
            </button>

            <label className="cr-btn">
              ⬆ Import Book / Library JSON
              <input
                type="file"
                accept="application/json,.json"
                onChange={(e) => void handleImportFile(e)}
                style={{ display: 'none' }}
                data-testid="import-json-input"
              />
            </label>
          </div>
        </section>
      </main>
    </div>
  );
}
