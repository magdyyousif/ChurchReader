import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import {
  adminApi,
  type AuthStatusResponse,
  type BookSummary,
  type EditableChunkDto,
  type TocChunkSummary,
  type TocSectionNode
} from '../api/adminApi';
import { AdminLoginScreen } from '../components/AdminLoginScreen';
import { AdminStatusBanner } from '../components/AdminStatusBanner';
import { useLiveReader } from '../hooks/useLiveReader';
import type { ChunkBlock } from '../types/live';

interface FlatChunkEntry {
  id: string;
  label: string;
  sectionTitleEn: string;
}

function flattenChunks(nodes: TocSectionNode[]): FlatChunkEntry[] {
  const out: FlatChunkEntry[] = [];
  const walk = (list: TocSectionNode[]) => {
    for (const n of list) {
      for (const ch of n.chunks as TocChunkSummary[]) {
        out.push({ id: ch.id, label: ch.label || ch.id, sectionTitleEn: n.titleEn });
      }
      walk(n.children);
    }
  };
  walk(nodes);
  return out;
}

interface EditorPageProps {
  initialAuth?: AuthStatusResponse | null;
  initialChunk?: EditableChunkDto | null;
  initialBooks?: BookSummary[];
  initialChunkList?: FlatChunkEntry[];
  disableNetwork?: boolean;
}

const SPEAKER_OPTIONS = ['P', 'D', 'C', 'R', 'D/C', 'None'];
const BLOCK_TYPES = ['verse', 'refrain', 'rubric', 'heading', 'subheading', 'cross_ref'];
const ALL_COLUMNS = ['en', 'cop', 'ar'];

export function EditorPage({
  initialAuth = null,
  initialChunk = null,
  initialBooks,
  initialChunkList,
  disableNetwork = false
}: EditorPageProps) {
  const [searchParams] = useSearchParams();
  const [auth, setAuth] = useState<AuthStatusResponse | null>(initialAuth);
  const [loadingAuth, setLoadingAuth] = useState(!disableNetwork && initialAuth === null);
  const [books, setBooks] = useState<BookSummary[]>(initialBooks ?? []);
  const [selectedBookId, setSelectedBookId] = useState<string>(initialBooks?.[0]?.id ?? '');
  const [chunkList, setChunkList] = useState<FlatChunkEntry[]>(initialChunkList ?? []);

  const [chunk, setChunk] = useState<EditableChunkDto | null>(initialChunk);
  const [busy, setBusy] = useState(false);
  const [statusMsg, setStatusMsg] = useState<string | null>(null);

  const { readerCount, status } = useLiveReader({ role: 'admin', disableNetwork });

  useEffect(() => {
    if (disableNetwork || initialAuth !== null) return;
    adminApi
      .getAuthStatus()
      .then(setAuth)
      .catch(() => setAuth({ authenticated: false, isActiveController: false }))
      .finally(() => setLoadingAuth(false));
  }, [disableNetwork, initialAuth]);

  const loadTocForBook = async (bookId: string) => {
    if (disableNetwork || !bookId) return;
    const toc = await adminApi.getBookToc(bookId);
    const flat = flattenChunks(toc.sections);
    setChunkList(flat);
    return flat;
  };

  useEffect(() => {
    if (disableNetwork || !auth?.authenticated) return;
    if (initialBooks === undefined) {
      adminApi
        .getBooks()
        .then((list) => {
          setBooks(list);
          setSelectedBookId((prev) => prev || list[0]?.id || '');
        })
        .catch(() => {});
    }
    const queryChunkId = searchParams.get('chunkId');
    if (queryChunkId && !initialChunk) {
      void loadChunk(queryChunkId);
    }
  }, [disableNetwork, auth?.authenticated, initialBooks, initialChunk, searchParams]);

  useEffect(() => {
    if (disableNetwork || initialChunkList !== undefined || !selectedBookId) return;
    void loadTocForBook(selectedBookId).then((flat) => {
      if (!chunk && flat && flat.length > 0 && !searchParams.get('chunkId')) {
        void loadChunk(flat[0].id);
      }
    });
  }, [disableNetwork, initialChunkList, selectedBookId]);

  const loadChunk = async (chunkId: string) => {
    setBusy(true);
    setStatusMsg(null);
    try {
      const dto = await adminApi.getEditableChunk(chunkId);
      setChunk(dto);
    } catch (err) {
      setStatusMsg((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const toggleColumn = (col: string) => {
    if (!chunk) return;
    const exists = chunk.columns.includes(col);
    const next = exists ? chunk.columns.filter((c) => c !== col) : ALL_COLUMNS.filter((c) => c === col || chunk.columns.includes(c));
    if (next.length === 0) return;
    setChunk({ ...chunk, columns: next });
  };

  const updateBlock = (index: number, patch: Partial<ChunkBlock>) => {
    if (!chunk) return;
    const blocks = chunk.blocks.map((b, i) => (i === index ? { ...b, ...patch } : b));
    setChunk({ ...chunk, blocks });
  };

  const addBlock = () => {
    if (!chunk) return;
    setChunk({
      ...chunk,
      blocks: [...chunk.blocks, { type: 'verse', speaker: chunk.speakerRole, en: '', cop: '', ar: '' }]
    });
  };

  const removeBlock = (index: number) => {
    if (!chunk || chunk.blocks.length <= 1) return;
    setChunk({ ...chunk, blocks: chunk.blocks.filter((_, i) => i !== index) });
  };

  const handleSave = async (pushLive: boolean) => {
    if (!chunk) return;
    setBusy(true);
    setStatusMsg(null);
    try {
      const updated = await adminApi.updateChunk(chunk.id, {
        label: chunk.label,
        speakerRole: chunk.speakerRole,
        isInaudible: chunk.isInaudible,
        isSeasonal: chunk.isSeasonal,
        liturgicalRuleJson: chunk.liturgicalRuleJson,
        crossRefSectionId: chunk.crossRefSectionId,
        columns: chunk.columns,
        blocks: chunk.blocks,
        pushLiveIfActive: pushLive
      });
      setChunk(updated);
      setStatusMsg(pushLive ? 'Saved and pushed live to tablets (if active).' : 'Saved changes.');
      if (selectedBookId) void loadTocForBook(selectedBookId);
    } catch (err) {
      setStatusMsg((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleSplitAt = async (blockIndex: number) => {
    if (!chunk) return;
    setBusy(true);
    setStatusMsg(null);
    try {
      const res = await adminApi.splitChunk(chunk.id, blockIndex);
      setChunk(res.firstChunk);
      setStatusMsg(`Split into "${res.firstChunk.label || res.firstChunk.id}" and "${res.secondChunk.label || res.secondChunk.id}".`);
      if (selectedBookId) void loadTocForBook(selectedBookId);
    } catch (err) {
      setStatusMsg((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleMergeNext = async () => {
    if (!chunk) return;
    setBusy(true);
    setStatusMsg(null);
    try {
      const merged = await adminApi.mergeWithNextChunk(chunk.id);
      setChunk(merged);
      setStatusMsg('Merged with the next stanza cleanly.');
      if (selectedBookId) void loadTocForBook(selectedBookId);
    } catch (err) {
      setStatusMsg((err as Error).message);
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
    <div className="cr-admin-root" data-testid="editor-page">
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
          <h1>Content Editor</h1>
          <Link to="/admin" className="cr-btn cr-btn-sm">
            ← Back to Live Deck
          </Link>
        </div>
        {statusMsg && (
          <p className="cr-admin-notice" role="status" data-testid="editor-status-msg">
            {statusMsg}
          </p>
        )}
      </div>

      <main className="cr-playlists-grid">
        {/* Chunk Picker */}
        <aside className="cr-panel-box">
          <label className="cr-field">
            <span>Prayer Book</span>
            <select value={selectedBookId} onChange={(e) => setSelectedBookId(e.target.value)}>
              {books.map((b) => (
                <option key={b.id} value={b.id}>
                  {b.titleEn}
                </option>
              ))}
            </select>
          </label>

          <div className="cr-editor-chunk-list">
            {chunkList.map((item) => (
              <button
                key={item.id}
                type="button"
                className={`cr-toc-chunk-btn ${chunk?.id === item.id ? 'is-active' : ''}`}
                onClick={() => void loadChunk(item.id)}
                data-testid={`editor-select-${item.id}`}
              >
                <span className="cr-toc-chunk-label">
                  <strong>{item.label}</strong>
                  <span className="cr-muted"> · {item.sectionTitleEn}</span>
                </span>
              </button>
            ))}
          </div>
        </aside>

        {/* Chunk & Block Editor */}
        <section className="cr-panel-box">
          {chunk ? (
            <div className="cr-editor-form">
              <div className="cr-panel-header">
                <span className="cr-eyebrow">Editing: {chunk.id}</span>
                <div className="cr-banner-right">
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm"
                    disabled={busy || !chunk.hasNextChunkInSection}
                    onClick={() => void handleMergeNext()}
                    data-testid="merge-next-btn"
                  >
                    Merge With Next
                  </button>
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm"
                    disabled={busy}
                    onClick={() => void handleSave(false)}
                    data-testid="save-chunk-btn"
                  >
                    Save
                  </button>
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm cr-btn-primary"
                    disabled={busy}
                    onClick={() => void handleSave(true)}
                    data-testid="save-push-chunk-btn"
                  >
                    Save &amp; Push Live
                  </button>
                </div>
              </div>

              <div className="cr-editor-meta-grid">
                <label className="cr-field">
                  <span>Stanza Label</span>
                  <input
                    type="text"
                    value={chunk.label ?? ''}
                    onChange={(e) => setChunk({ ...chunk, label: e.target.value })}
                    data-testid="editor-label-input"
                  />
                </label>

                <label className="cr-field">
                  <span>Speaker Role</span>
                  <select
                    value={chunk.speakerRole}
                    onChange={(e) => setChunk({ ...chunk, speakerRole: e.target.value })}
                  >
                    {SPEAKER_OPTIONS.map((sp) => (
                      <option key={sp} value={sp}>
                        {sp}
                      </option>
                    ))}
                  </select>
                </label>

                <label className="cr-field">
                  <span>Cross-Ref Section ID</span>
                  <input
                    type="text"
                    value={chunk.crossRefSectionId ?? ''}
                    onChange={(e) => setChunk({ ...chunk, crossRefSectionId: e.target.value || null })}
                    placeholder="e.g. sec-psalm-150"
                  />
                </label>
              </div>

              <div className="cr-editor-flags">
                <span>Columns:</span>
                {ALL_COLUMNS.map((col) => (
                  <label key={col} className="cr-check-pill">
                    <input
                      type="checkbox"
                      checked={chunk.columns.includes(col)}
                      onChange={() => toggleColumn(col)}
                    />
                    {col.toUpperCase()}
                  </label>
                ))}

                <label className="cr-check-pill">
                  <input
                    type="checkbox"
                    checked={chunk.isInaudible}
                    onChange={(e) => setChunk({ ...chunk, isInaudible: e.target.checked })}
                  />
                  Inaudible / Silent
                </label>

                <label className="cr-check-pill">
                  <input
                    type="checkbox"
                    checked={chunk.isSeasonal}
                    onChange={(e) => setChunk({ ...chunk, isSeasonal: e.target.checked })}
                  />
                  Seasonal
                </label>
              </div>

              <label className="cr-field">
                <span>Liturgical Rule JSON (optional)</span>
                <input
                  type="text"
                  value={chunk.liturgicalRuleJson ?? ''}
                  onChange={(e) => setChunk({ ...chunk, liturgicalRuleJson: e.target.value || null })}
                  placeholder='{"matchMode":"any","rules":[{"seasons":["GreatLent"]}]}'
                />
              </label>

              {/* Blocks Editor */}
              <div className="cr-editor-blocks">
                <div className="cr-panel-header">
                  <span className="cr-eyebrow">Blocks ({chunk.blocks.length})</span>
                  <button type="button" className="cr-btn cr-btn-sm" onClick={addBlock} data-testid="add-block-btn">
                    + Add Block
                  </button>
                </div>

                {chunk.blocks.map((blk, idx) => (
                  <div key={idx} className="cr-editor-block-card" data-testid={`editor-block-${idx}`}>
                    <div className="cr-editor-block-top">
                      <select
                        value={blk.type}
                        onChange={(e) => updateBlock(idx, { type: e.target.value })}
                        aria-label={`Block ${idx + 1} type`}
                      >
                        {BLOCK_TYPES.map((t) => (
                          <option key={t} value={t}>
                            {t}
                          </option>
                        ))}
                      </select>

                      <select
                        value={blk.speaker ?? 'None'}
                        onChange={(e) => updateBlock(idx, { speaker: e.target.value === 'None' ? null : e.target.value })}
                        aria-label={`Block ${idx + 1} speaker`}
                      >
                        {SPEAKER_OPTIONS.map((sp) => (
                          <option key={sp} value={sp}>
                            Speaker: {sp}
                          </option>
                        ))}
                      </select>

                      <div className="cr-banner-right">
                        {idx > 0 && (
                          <button
                            type="button"
                            className="cr-btn cr-btn-sm"
                            disabled={busy}
                            onClick={() => void handleSplitAt(idx)}
                            data-testid={`split-at-${idx}`}
                          >
                            ✂ Split Here
                          </button>
                        )}
                        <button
                          type="button"
                          className="cr-btn cr-btn-sm cr-btn-ghost"
                          disabled={chunk.blocks.length <= 1}
                          onClick={() => removeBlock(idx)}
                        >
                          Remove
                        </button>
                      </div>
                    </div>

                    <div className="cr-editor-langs">
                      {chunk.columns.includes('en') && (
                        <label className="cr-field">
                          <span>English</span>
                          <textarea
                            rows={3}
                            value={blk.en ?? ''}
                            onChange={(e) => updateBlock(idx, { en: e.target.value })}
                            data-testid={`block-${idx}-en`}
                          />
                        </label>
                      )}
                      {chunk.columns.includes('cop') && (
                        <label className="cr-field">
                          <span>Coptic (Unicode)</span>
                          <textarea
                            rows={3}
                            className="cr-input-coptic"
                            value={blk.cop ?? ''}
                            onChange={(e) => updateBlock(idx, { cop: e.target.value })}
                            data-testid={`block-${idx}-cop`}
                          />
                        </label>
                      )}
                      {chunk.columns.includes('ar') && (
                        <label className="cr-field">
                          <span>Arabic (RTL)</span>
                          <textarea
                            rows={3}
                            dir="rtl"
                            className="cr-input-arabic"
                            value={blk.ar ?? ''}
                            onChange={(e) => updateBlock(idx, { ar: e.target.value })}
                            data-testid={`block-${idx}-ar`}
                          />
                        </label>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          ) : (
            <p className="cr-muted">Select a stanza on the left to edit typos, split, or merge.</p>
          )}
        </section>
      </main>
    </div>
  );
}
