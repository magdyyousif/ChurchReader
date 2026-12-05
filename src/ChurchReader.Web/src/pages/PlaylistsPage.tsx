import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  adminApi,
  type AuthStatusResponse,
  type BookSummary,
  type PlaylistSummary,
  type TocSectionNode
} from '../api/adminApi';
import { AdminLoginScreen } from '../components/AdminLoginScreen';
import { AdminStatusBanner } from '../components/AdminStatusBanner';
import { useLiveReader } from '../hooks/useLiveReader';

interface DraftItem {
  sectionId: string;
  bookTitleEn: string;
  sectionTitleEn: string;
  isSkipped: boolean;
}

function flattenSections(nodes: TocSectionNode[], bookTitleEn: string): { id: string; titleEn: string; bookTitleEn: string; hasChunks: boolean }[] {
  const out: { id: string; titleEn: string; bookTitleEn: string; hasChunks: boolean }[] = [];
  const walk = (list: TocSectionNode[]) => {
    for (const n of list) {
      if (n.chunks.length > 0) {
        out.push({ id: n.id, titleEn: n.titleEn, bookTitleEn, hasChunks: true });
      }
      walk(n.children);
    }
  };
  walk(nodes);
  return out;
}

interface PlaylistsPageProps {
  initialAuth?: AuthStatusResponse | null;
  initialPlaylists?: PlaylistSummary[];
  initialBooks?: BookSummary[];
  initialAvailableSections?: { id: string; titleEn: string; bookTitleEn: string }[];
  disableNetwork?: boolean;
}

export function PlaylistsPage({
  initialAuth = null,
  initialPlaylists,
  initialBooks,
  initialAvailableSections,
  disableNetwork = false
}: PlaylistsPageProps) {
  const navigate = useNavigate();
  const [auth, setAuth] = useState<AuthStatusResponse | null>(initialAuth);
  const [loadingAuth, setLoadingAuth] = useState(!disableNetwork && initialAuth === null);
  const [playlists, setPlaylists] = useState<PlaylistSummary[]>(initialPlaylists ?? []);
  const [books, setBooks] = useState<BookSummary[]>(initialBooks ?? []);
  const [selectedBookId, setSelectedBookId] = useState<string>(initialBooks?.[0]?.id ?? '');
  const [availableSections, setAvailableSections] = useState<{ id: string; titleEn: string; bookTitleEn: string }[]>(
    initialAvailableSections ?? []
  );

  // Editor state
  const [editingId, setEditingId] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [draftItems, setDraftItems] = useState<DraftItem[]>([]);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const { state, readerCount, status } = useLiveReader({ role: 'admin', disableNetwork });

  useEffect(() => {
    if (disableNetwork || initialAuth !== null) return;
    adminApi
      .getAuthStatus()
      .then(setAuth)
      .catch(() => setAuth({ authenticated: false, isActiveController: false }))
      .finally(() => setLoadingAuth(false));
  }, [disableNetwork, initialAuth]);

  const loadPlaylists = async () => {
    if (disableNetwork) return;
    const list = await adminApi.getPlaylists();
    setPlaylists(list);
  };

  useEffect(() => {
    if (disableNetwork || !auth?.authenticated) return;
    if (initialPlaylists === undefined) void loadPlaylists();
    if (initialBooks === undefined) {
      adminApi
        .getBooks()
        .then((list) => {
          setBooks(list);
          setSelectedBookId((prev) => prev || list[0]?.id || '');
        })
        .catch(() => {});
    }
  }, [disableNetwork, auth?.authenticated, initialPlaylists, initialBooks]);

  useEffect(() => {
    if (disableNetwork || initialAvailableSections !== undefined || !selectedBookId) return;
    adminApi
      .getBookToc(selectedBookId)
      .then((toc) => setAvailableSections(flattenSections(toc.sections, toc.book.titleEn)))
      .catch(() => {});
  }, [disableNetwork, initialAvailableSections, selectedBookId]);

  const startNew = () => {
    setEditingId(null);
    setName('');
    setDescription('');
    setDraftItems([]);
    setMessage(null);
  };

  const selectPlaylist = async (id: string) => {
    setBusy(true);
    setMessage(null);
    try {
      const detail = await adminApi.getPlaylist(id);
      setEditingId(detail.playlist.id);
      setName(detail.playlist.name);
      setDescription(detail.playlist.description ?? '');
      setDraftItems(
        detail.items.map((i) => ({
          sectionId: i.sectionId,
          bookTitleEn: i.bookTitleEn,
          sectionTitleEn: i.sectionTitleEn,
          isSkipped: i.isSkipped
        }))
      );
    } finally {
      setBusy(false);
    }
  };

  const addSection = (sec: { id: string; titleEn: string; bookTitleEn: string }) => {
    setDraftItems((prev) => [
      ...prev,
      { sectionId: sec.id, bookTitleEn: sec.bookTitleEn, sectionTitleEn: sec.titleEn, isSkipped: false }
    ]);
  };

  const moveItem = (index: number, delta: -1 | 1) => {
    setDraftItems((prev) => {
      const target = index + delta;
      if (target < 0 || target >= prev.length) return prev;
      const copy = [...prev];
      const [item] = copy.splice(index, 1);
      copy.splice(target, 0, item);
      return copy;
    });
  };

  const toggleSkip = (index: number) => {
    setDraftItems((prev) =>
      prev.map((item, idx) => (idx === index ? { ...item, isSkipped: !item.isSkipped } : item))
    );
  };

  const removeItem = (index: number) => {
    setDraftItems((prev) => prev.filter((_, idx) => idx !== index));
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) return;
    setBusy(true);
    setMessage(null);
    try {
      const req = {
        id: editingId,
        name: name.trim(),
        description: description.trim() || null,
        items: draftItems.map((d) => ({ sectionId: d.sectionId, isSkipped: d.isSkipped }))
      };
      const saved = editingId
        ? await adminApi.updatePlaylist(editingId, req)
        : await adminApi.createPlaylist(req);
      setEditingId(saved.playlist.id);
      setMessage(`Saved playlist "${saved.playlist.name}".`);
      await loadPlaylists();
    } catch (err) {
      setMessage((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleActivate = async (playlistId: string) => {
    setBusy(true);
    setMessage(null);
    try {
      await adminApi.setActivePlaylist(playlistId, true);
      navigate('/admin');
    } catch (err) {
      setMessage((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleDelete = async (playlistId: string) => {
    setBusy(true);
    setMessage(null);
    try {
      await adminApi.deletePlaylist(playlistId);
      if (editingId === playlistId) startNew();
      await loadPlaylists();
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
    return <AdminLoginScreen onLoggedIn={setAuth} />;
  }

  return (
    <div className="cr-admin-root" data-testid="playlists-page">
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
          <h1>Service Playlists</h1>
          <Link to="/admin" className="cr-btn cr-btn-sm">
            ← Back to Live Deck
          </Link>
        </div>
        {message && (
          <p className="cr-admin-notice" role="status" data-testid="playlist-message">
            {message}
          </p>
        )}
      </div>

      <main className="cr-playlists-grid">
        {/* Saved Playlists Column */}
        <section className="cr-panel-box">
          <div className="cr-panel-header">
            <span className="cr-eyebrow">Saved Playlists</span>
            <button type="button" className="cr-btn cr-btn-sm cr-btn-primary" onClick={startNew} data-testid="new-playlist-btn">
              + New
            </button>
          </div>

          {playlists.length === 0 ? (
            <p className="cr-muted">No playlists yet. Create one to pre-order or skip sections across books.</p>
          ) : (
            <div className="cr-playlist-list">
              {playlists.map((pl) => {
                const isLive = state?.activePlaylistId === pl.id;
                return (
                  <div key={pl.id} className={`cr-playlist-card ${isLive ? 'is-live' : ''}`} data-testid={`playlist-card-${pl.id}`}>
                    <div className="cr-playlist-card-top">
                      <strong>{pl.name}</strong>
                      <span className="cr-muted">
                        {pl.activeItemCount}/{pl.itemCount} active
                      </span>
                    </div>
                    {pl.description && <p className="cr-muted cr-playlist-desc">{pl.description}</p>}
                    <div className="cr-playlist-card-actions">
                      <button type="button" className="cr-btn cr-btn-sm" onClick={() => void selectPlaylist(pl.id)}>
                        Edit
                      </button>
                      <button
                        type="button"
                        className="cr-btn cr-btn-sm cr-btn-primary"
                        disabled={!auth.isActiveController || busy}
                        onClick={() => void handleActivate(pl.id)}
                        data-testid={`activate-playlist-${pl.id}`}
                      >
                        {isLive ? '● Active' : 'Activate'}
                      </button>
                      <button
                        type="button"
                        className="cr-btn cr-btn-sm cr-btn-ghost"
                        disabled={busy}
                        onClick={() => void handleDelete(pl.id)}
                      >
                        Delete
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          )}
        </section>

        {/* Playlist Builder Column */}
        <section className="cr-panel-box">
          <form className="cr-playlist-form" onSubmit={handleSave}>
            <div className="cr-panel-header">
              <span className="cr-eyebrow">{editingId ? 'Edit Playlist' : 'New Service Playlist'}</span>
              <button type="submit" className="cr-btn cr-btn-sm cr-btn-primary" disabled={!name.trim() || busy} data-testid="save-playlist-btn">
                Save Playlist
              </button>
            </div>

            <label className="cr-field">
              <span>Playlist Name</span>
              <input
                type="text"
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="e.g. Sunday St. Basil Liturgy"
                data-testid="playlist-name-input"
              />
            </label>

            <label className="cr-field">
              <span>Description (optional)</span>
              <input
                type="text"
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                placeholder="Notes for deacons..."
              />
            </label>

            <div className="cr-draft-items" data-testid="playlist-draft-items">
              <span className="cr-eyebrow">Ordered Service Sections ({draftItems.length})</span>
              {draftItems.length === 0 ? (
                <p className="cr-muted">Add sections from the picker below to build your service order.</p>
              ) : (
                draftItems.map((item, idx) => (
                  <div
                    key={`${item.sectionId}-${idx}`}
                    className={`cr-draft-row ${item.isSkipped ? 'is-skipped' : ''}`}
                    data-testid={`draft-row-${idx}`}
                  >
                    <div className="cr-draft-info">
                      <strong>
                        {idx + 1}. {item.sectionTitleEn}
                      </strong>
                      <span className="cr-muted">{item.bookTitleEn}</span>
                    </div>
                    <div className="cr-draft-controls">
                      <button type="button" className="cr-btn cr-btn-sm" disabled={idx === 0} onClick={() => moveItem(idx, -1)} aria-label="Move up">
                        ↑
                      </button>
                      <button type="button" className="cr-btn cr-btn-sm" disabled={idx === draftItems.length - 1} onClick={() => moveItem(idx, 1)} aria-label="Move down">
                        ↓
                      </button>
                      <button
                        type="button"
                        className={`cr-btn cr-btn-sm ${item.isSkipped ? 'cr-btn-warning' : ''}`}
                        onClick={() => toggleSkip(idx)}
                        data-testid={`toggle-skip-${idx}`}
                      >
                        {item.isSkipped ? 'Skipped' : 'Active'}
                      </button>
                      <button type="button" className="cr-btn cr-btn-sm cr-btn-ghost" onClick={() => removeItem(idx)}>
                        ✕
                      </button>
                    </div>
                  </div>
                ))
              )}
            </div>
          </form>

          {/* Add Sections Picker */}
          <div className="cr-section-picker">
            <span className="cr-eyebrow">Add Sections From Books</span>
            <select
              className="cr-search-book-filter"
              value={selectedBookId}
              onChange={(e) => setSelectedBookId(e.target.value)}
            >
              {books.map((b) => (
                <option key={b.id} value={b.id}>
                  {b.titleEn}
                </option>
              ))}
            </select>

            <div className="cr-picker-list">
              {availableSections.map((sec) => (
                <button
                  key={sec.id}
                  type="button"
                  className="cr-picker-btn"
                  onClick={() => addSection(sec)}
                  data-testid={`add-section-${sec.id}`}
                >
                  <span>+ {sec.titleEn}</span>
                </button>
              ))}
            </div>
          </div>
        </section>
      </main>
    </div>
  );
}
