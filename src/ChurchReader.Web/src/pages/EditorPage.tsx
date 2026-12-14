import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import {
  adminApi,
  type AuthStatusResponse,
  type BookSummary,
  type CopticSeasonDefinition,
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

interface FlatSectionOption {
  id: string;
  label: string;
}

function flattenSections(nodes: TocSectionNode[], depth = 0): FlatSectionOption[] {
  const out: FlatSectionOption[] = [];
  for (const n of nodes) {
    const indent = depth > 0 ? `${'— '.repeat(depth)}` : '';
    out.push({ id: n.id, label: `${indent}${n.titleEn}` });
    out.push(...flattenSections(n.children, depth + 1));
  }
  return out;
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
const SEASONAL_WORD_TOKENS = [
  { key: 'ChristAction', label: '{{ChristAction}} (Seasonal phrase)' },
  { key: 'SeasonalBlessing', label: '{{SeasonalBlessing}} (Waters/Seeds/Air)' },
  { key: 'PopeName', label: '{{PopeName}} (Church Profile)' },
  { key: 'BishopName', label: '{{BishopName}} (Church Profile)' }
];

const FALLBACK_SEASONS: CopticSeasonDefinition[] = [
  { id: 'Annual', nameEn: 'Annual Season', nameAr: 'السنوي', category: 'Annual', typicalDates: 'Standard days', impliedSeasons: [] },
  { id: 'Nairouz', nameEn: 'Feast of El-Nairouz', nameAr: 'عيد النيروز', category: 'Season', typicalDates: '1–16 Tout', impliedSeasons: [] },
  { id: 'FeastOfTheCross', nameEn: 'Feast of the Glorious Cross', nameAr: 'عيد الصليب', category: 'MinorFeast', typicalDates: '17–19 Tout', impliedSeasons: [] },
  { id: 'NativityFast', nameEn: 'Nativity Fast', nameAr: 'صوم الميلاد', category: 'Fast', typicalDates: '16 Hatour – 28 Kiahk', impliedSeasons: [] },
  { id: 'Kiahk', nameEn: 'Month of Kiahk', nameAr: 'شهر كيهك', category: 'Season', typicalDates: '1–28 Kiahk', impliedSeasons: ['NativityFast'] },
  { id: 'NativityFeast', nameEn: 'Feast of the Nativity', nameAr: 'عيد الميلاد', category: 'MajorFeast', typicalDates: '29 Kiahk – 6 Touba', impliedSeasons: [] },
  { id: 'Theophany', nameEn: 'Feast of the Theophany', nameAr: 'عيد الغطاس', category: 'MajorFeast', typicalDates: '11–12 Touba', impliedSeasons: [] },
  { id: 'GreatLent', nameEn: 'Great Lent', nameAr: 'الصوم الكبير', category: 'Fast', typicalDates: 'Pascha −56 to −9', impliedSeasons: [] },
  { id: 'PalmSunday', nameEn: 'Palm Sunday', nameAr: 'أحد الشعانين', category: 'MajorFeast', typicalDates: 'Pascha −7', impliedSeasons: [] },
  { id: 'HolyPascha', nameEn: 'Holy Pascha Week', nameAr: 'أسبوع الآلام', category: 'Fast', typicalDates: 'Pascha −6 to −1', impliedSeasons: [] },
  { id: 'Resurrection', nameEn: 'Feast of the Resurrection', nameAr: 'عيد القيامة', category: 'MajorFeast', typicalDates: 'Pascha', impliedSeasons: ['Holy50Days'] },
  { id: 'Holy50Days', nameEn: 'Holy Fifty Days', nameAr: 'الخماسين المقدسة', category: 'Season', typicalDates: 'Pascha to Pentecost', impliedSeasons: [] },
  { id: 'Ascension', nameEn: 'Feast of the Ascension', nameAr: 'عيد الصعود', category: 'MajorFeast', typicalDates: 'Pascha +39', impliedSeasons: ['Holy50Days'] },
  { id: 'Pentecost', nameEn: 'Feast of Pentecost', nameAr: 'عيد العنصرة', category: 'MajorFeast', typicalDates: 'Pascha +49', impliedSeasons: ['Holy50Days'] },
  { id: 'ApostlesFast', nameEn: "Apostles' Fast", nameAr: 'صوم الرسل', category: 'Fast', typicalDates: 'After Pentecost – 4 Abib', impliedSeasons: [] },
  { id: 'StMaryFast', nameEn: "St. Mary's Fast", nameAr: 'صوم العذراء', category: 'Fast', typicalDates: '1–15 Mesra', impliedSeasons: [] }
];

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
  const [seasons, setSeasons] = useState<CopticSeasonDefinition[]>(FALLBACK_SEASONS);
  const [quickSeasonId, setQuickSeasonId] = useState('');
  const [quickCopticMmDd, setQuickCopticMmDd] = useState('');
  const [quickAgriPeriod, setQuickAgriPeriod] = useState('');
  const [linkTargetBookId, setLinkTargetBookId] = useState('');
  const [linkTargetSections, setLinkTargetSections] = useState<FlatSectionOption[]>([]);
  const [linkTargetSectionId, setLinkTargetSectionId] = useState('');
  const [sectionCommentaryTitle, setSectionCommentaryTitle] = useState('');
  const [sectionCommentaryEn, setSectionCommentaryEn] = useState('');
  const [sectionCommentaryAr, setSectionCommentaryAr] = useState('');
  const [busy, setBusy] = useState(false);
  const [statusMsg, setStatusMsg] = useState<string | null>(null);

  const { readerCount, status } = useLiveReader({ role: 'admin', disableNetwork });

  useEffect(() => {
    if (disableNetwork) return;
    adminApi
      .getSeasons()
      .then((res) => {
        if (res.seasons?.length) setSeasons(res.seasons);
      })
      .catch(() => {});
  }, [disableNetwork]);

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

  useEffect(() => {
    if (disableNetwork || !linkTargetBookId) {
      setLinkTargetSections([]);
      setLinkTargetSectionId('');
      return;
    }
    adminApi
      .getBookToc(linkTargetBookId)
      .then((toc) => {
        const flat = flattenSections(toc.sections);
        setLinkTargetSections(flat);
        setLinkTargetSectionId(flat[0]?.id ?? '');
      })
      .catch(() => {
        setLinkTargetSections([]);
        setLinkTargetSectionId('');
      });
  }, [disableNetwork, linkTargetBookId]);

  useEffect(() => {
    if (disableNetwork || !chunk?.sectionId) {
      return;
    }
    let cancelled = false;
    adminApi
      .getSectionCommentary(chunk.sectionId)
      .then((res) => {
        if (cancelled) return;
        setSectionCommentaryTitle(res.titleEn || chunk.sectionId);
        setSectionCommentaryEn(res.commentaryEn ?? '');
        setSectionCommentaryAr(res.commentaryAr ?? '');
      })
      .catch(() => {
        if (cancelled) return;
        setSectionCommentaryTitle(chunk.sectionId);
        setSectionCommentaryEn('');
        setSectionCommentaryAr('');
      });
    return () => {
      cancelled = true;
    };
  }, [disableNetwork, chunk?.sectionId]);

  const handleSaveSectionCommentary = async (clear = false) => {
    if (!chunk) return;
    setBusy(true);
    setStatusMsg(null);
    try {
      const nextEn = clear ? null : sectionCommentaryEn.trim() || null;
      const nextAr = clear ? null : sectionCommentaryAr.trim() || null;
      const res = await adminApi.setSectionCommentary(chunk.sectionId, nextEn, nextAr);
      setSectionCommentaryEn(res.commentaryEn ?? '');
      setSectionCommentaryAr(res.commentaryAr ?? '');
      setStatusMsg(
        clear
          ? `Cleared commentary for section "${sectionCommentaryTitle || chunk.sectionId}".`
          : `Saved commentary for section "${sectionCommentaryTitle || chunk.sectionId}" (now available on tablets).`
      );
      if (selectedBookId) void loadTocForBook(selectedBookId);
    } catch (err) {
      setStatusMsg((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const handleAddCrossBookLink = () => {
    if (!chunk || !linkTargetSectionId) return;
    const book = books.find((b) => b.id === linkTargetBookId);
    const sec = linkTargetSections.find((s) => s.id === linkTargetSectionId);
    const displayLabel = sec
      ? `${book?.titleEn ?? linkTargetBookId} — ${sec.label.replace(/^—\s*/, '')}`
      : linkTargetSectionId;

    if (!chunk.crossRefSectionId) {
      setChunk({ ...chunk, crossRefSectionId: linkTargetSectionId });
    } else {
      setChunk({
        ...chunk,
        blocks: [
          ...chunk.blocks,
          {
            type: 'cross_ref',
            speaker: null,
            en: `Link: ${displayLabel}`,
            crossRefSectionId: linkTargetSectionId
          }
        ]
      });
    }
    setStatusMsg(`Added cross-book link to "${displayLabel}" (click Save to persist).`);
  };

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

  const buildQuickRuleJson = (): string | null => {
    const rule: Record<string, unknown> = {};
    if (quickSeasonId) rule.seasons = [quickSeasonId];
    if (quickCopticMmDd.trim()) rule.copticDate = quickCopticMmDd.trim();
    if (quickAgriPeriod) rule.agriculturalPeriods = [quickAgriPeriod];
    if (Object.keys(rule).length === 0) return null;
    rule.priority = quickCopticMmDd.trim() ? 40 : 25;
    return JSON.stringify(rule);
  };

  const handleApplyRuleToChunk = () => {
    if (!chunk) return;
    const ruleJson = buildQuickRuleJson();
    setChunk({
      ...chunk,
      isSeasonal: Boolean(ruleJson),
      liturgicalRuleJson: ruleJson
    });
    setStatusMsg(ruleJson ? 'Applied season/day rule to stanza (click Save to persist).' : 'Cleared season rule (All Seasons).');
  };

  const handleApplyRuleToSection = async () => {
    if (!chunk) return;
    setBusy(true);
    setStatusMsg(null);
    try {
      const ruleJson = buildQuickRuleJson();
      await adminApi.setSectionRule(chunk.sectionId, ruleJson);
      setStatusMsg(
        ruleJson
          ? `Assigned season/day rule to parent section (${chunk.sectionId}).`
          : `Cleared season/day rule on parent section (${chunk.sectionId}) — now All Seasons.`
      );
      if (selectedBookId) void loadTocForBook(selectedBookId);
    } catch (err) {
      setStatusMsg((err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const insertSeasonalToken = (blockIndex: number, tokenKey: string) => {
    if (!chunk) return;
    const blk = chunk.blocks[blockIndex];
    if (!blk) return;
    const token = `{{${tokenKey}}}`;
    updateBlock(blockIndex, {
      en: blk.en ? `${blk.en} ${token}` : token,
      cop: blk.cop ? `${blk.cop} ${token}` : blk.cop,
      ar: blk.ar ? `${blk.ar} ${token}` : blk.ar
    });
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

              <div className="cr-season-builder" data-testid="cross-book-link-builder">
                <div className="cr-eyebrow">Cross-Book Jump Link Builder (Link to Another Book / Hour)</div>
                <div className="cr-editor-meta-grid">
                  <label className="cr-field">
                    <span>Target Book</span>
                    <select
                      value={linkTargetBookId}
                      onChange={(e) => setLinkTargetBookId(e.target.value)}
                      data-testid="link-target-book-select"
                    >
                      <option value="">Choose a book…</option>
                      {books.map((b) => (
                        <option key={b.id} value={b.id}>
                          {b.titleEn}
                        </option>
                      ))}
                    </select>
                  </label>

                  <label className="cr-field">
                    <span>Target Section</span>
                    <select
                      value={linkTargetSectionId}
                      onChange={(e) => setLinkTargetSectionId(e.target.value)}
                      disabled={!linkTargetBookId}
                      data-testid="link-target-section-select"
                    >
                      {linkTargetBookId && (
                        <option value={`book:${linkTargetBookId}`}>★ Today&apos;s Reading / Start of Book</option>
                      )}
                      {linkTargetSections.map((s) => (
                        <option key={s.id} value={s.id}>
                          {s.label}
                        </option>
                      ))}
                    </select>
                  </label>

                  <div className="cr-field" style={{ justifyContent: 'flex-end' }}>
                    <button
                      type="button"
                      className="cr-btn cr-btn-sm"
                      disabled={!linkTargetSectionId}
                      onClick={handleAddCrossBookLink}
                      data-testid="add-cross-book-link-btn"
                    >
                      + Add Cross-Book Link
                    </button>
                  </div>
                </div>
              </div>

              <div className="cr-season-builder" data-testid="season-rule-builder">
                <div className="cr-eyebrow">Church Season / Coptic Day Association (Section or Stanza)</div>
                <div className="cr-editor-meta-grid">
                  <label className="cr-field">
                    <span>Church Season</span>
                    <select
                      value={quickSeasonId}
                      onChange={(e) => setQuickSeasonId(e.target.value)}
                      data-testid="rule-season-select"
                    >
                      <option value="">Any / All Seasons</option>
                      {seasons.map((s) => (
                        <option key={s.id} value={s.id}>
                          {s.nameEn} ({s.typicalDates})
                        </option>
                      ))}
                    </select>
                  </label>

                  <label className="cr-field">
                    <span>Coptic Day (MM-DD)</span>
                    <input
                      type="text"
                      value={quickCopticMmDd}
                      onChange={(e) => setQuickCopticMmDd(e.target.value)}
                      placeholder="e.g. 04-29 (29 Kiahk)"
                      data-testid="rule-coptic-mmdd"
                    />
                  </label>

                  <label className="cr-field">
                    <span>Agricultural Period</span>
                    <select
                      value={quickAgriPeriod}
                      onChange={(e) => setQuickAgriPeriod(e.target.value)}
                      data-testid="rule-agri-select"
                    >
                      <option value="">None</option>
                      <option value="WatersOfRivers">Waters of the Rivers (12 Baouna–9 Babah)</option>
                      <option value="SeedsAndHerbs">Seeds &amp; Herbs (10 Babah–10 Touba)</option>
                      <option value="AirOfHeaven">Air of Heaven (11 Touba–11 Baouna)</option>
                    </select>
                  </label>
                </div>

                <div className="cr-season-builder-actions">
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm"
                    onClick={handleApplyRuleToChunk}
                    data-testid="apply-rule-chunk-btn"
                  >
                    Apply to This Stanza
                  </button>
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm"
                    disabled={busy}
                    onClick={() => void handleApplyRuleToSection()}
                    data-testid="apply-rule-section-btn"
                  >
                    Apply to Entire Section ({chunk.sectionId})
                  </button>
                </div>

                <label className="cr-field">
                  <span>Liturgical Rule JSON (advanced / custom)</span>
                  <input
                    type="text"
                    value={chunk.liturgicalRuleJson ?? ''}
                    onChange={(e) =>
                      setChunk({
                        ...chunk,
                        liturgicalRuleJson: e.target.value || null,
                        isSeasonal: Boolean(e.target.value.trim()) || chunk.isSeasonal
                      })
                    }
                    placeholder='{"seasons":["GreatLent"],"priority":25}'
                    data-testid="editor-rule-json-input"
                  />
                </label>
              </div>

              {/* Section Commentary Editor (Congregation Tablet Dialog — CR-44) */}
              <div className="cr-season-builder" data-testid="section-commentary-editor">
                <div className="cr-eyebrow">
                  Section Commentary ({sectionCommentaryTitle || chunk.sectionId})
                </div>
                <p className="cr-muted" style={{ margin: 0, fontSize: '0.83rem' }}>
                  Hidden by default on tablets. Individuals on their tablets can tap <strong>📖 Commentary</strong> to
                  read this in a collapsible dialog while continuing to follow the live service.
                </p>
                <div className="cr-editor-langs">
                  <label className="cr-field">
                    <span>Commentary (English)</span>
                    <textarea
                      rows={3}
                      value={sectionCommentaryEn}
                      onChange={(e) => setSectionCommentaryEn(e.target.value)}
                      placeholder="Optional theological, historical, or spiritual notes on this section…"
                      data-testid="section-commentary-en"
                    />
                  </label>
                  <label className="cr-field">
                    <span>Commentary (Arabic / تفسير)</span>
                    <textarea
                      rows={3}
                      dir="rtl"
                      className="cr-input-arabic"
                      value={sectionCommentaryAr}
                      onChange={(e) => setSectionCommentaryAr(e.target.value)}
                      placeholder="تفسير أو شرح اختياري لهذا الجزء يظهر للقارئ عند الضغط على تفسير…"
                      data-testid="section-commentary-ar"
                    />
                  </label>
                </div>
                <div className="cr-season-builder-actions">
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm cr-btn-primary"
                    disabled={busy}
                    onClick={() => void handleSaveSectionCommentary(false)}
                    data-testid="save-section-commentary-btn"
                  >
                    Save Section Commentary
                  </button>
                  <button
                    type="button"
                    className="cr-btn cr-btn-sm cr-btn-ghost"
                    disabled={busy || (!sectionCommentaryEn.trim() && !sectionCommentaryAr.trim())}
                    onClick={() => void handleSaveSectionCommentary(true)}
                    data-testid="clear-section-commentary-btn"
                  >
                    Clear Commentary
                  </button>
                </div>
              </div>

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
                        <select
                          aria-label={`Insert seasonal word token into block ${idx + 1}`}
                          defaultValue=""
                          onChange={(e) => {
                            if (e.target.value) {
                              insertSeasonalToken(idx, e.target.value);
                              e.target.value = '';
                            }
                          }}
                        >
                          <option value="">+ Seasonal Word…</option>
                          {SEASONAL_WORD_TOKENS.map((t) => (
                            <option key={t.key} value={t.key}>
                              {t.label}
                            </option>
                          ))}
                        </select>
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
