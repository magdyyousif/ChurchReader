import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  adminApi,
  type AuthStatusResponse,
  type BookSummary,
  type DailyReadingItem,
  type EvaluatedBookToc,
  type QuickPinItem
} from '../api/adminApi';
import { AdminFocusView } from '../components/AdminFocusView';
import { AdminLoginScreen } from '../components/AdminLoginScreen';
import { AdminStatusBanner } from '../components/AdminStatusBanner';
import { CopticCalendarBar } from '../components/CopticCalendarBar';
import { LiveOperatingDeck } from '../components/LiveOperatingDeck';
import { QuickTocDrawer } from '../components/QuickTocDrawer';
import { TocAndSearchPanel } from '../components/TocAndSearchPanel';
import { useLiveReader } from '../hooks/useLiveReader';
import type { LiveStatePayload, SectionBlockStreamResponse } from '../types/live';
import {
  createDomBlockMeasurer,
  findPageIndexForBlock,
  findPageIndexForChunk,
  getViewportBudget,
  loadStoredFitMode,
  paginateSectionBlocks,
  saveStoredFitMode,
  type DynamicFitMode
} from '../utils/dynamicPaginator';

interface AdminPageProps {
  initialAuth?: AuthStatusResponse | null;
  initialLiveState?: LiveStatePayload | null;
  initialQuickPins?: QuickPinItem[];
  initialBooks?: BookSummary[];
  initialToc?: EvaluatedBookToc | null;
  initialReadings?: DailyReadingItem[];
  initialViewMode?: 'focus' | 'full';
  initialFitMode?: DynamicFitMode;
  disableNetwork?: boolean;
}

export function AdminPage({
  initialAuth = null,
  initialLiveState = null,
  initialQuickPins,
  initialBooks,
  initialToc,
  initialReadings,
  initialViewMode = 'focus',
  initialFitMode,
  disableNetwork = false
}: AdminPageProps) {
  const [auth, setAuth] = useState<AuthStatusResponse | null>(initialAuth);
  const [loadingAuth, setLoadingAuth] = useState(!disableNetwork && initialAuth === null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [quickPins, setQuickPins] = useState<QuickPinItem[]>(initialQuickPins ?? []);
  const [jumpHistory, setJumpHistory] = useState<{ chunkId: string; playlistId?: string | null }[]>([]);
  const [navTab, setNavTab] = useState<'toc' | 'search'>('toc');
  const [mobilePane, setMobilePane] = useState<'deck' | 'nav'>('deck');
  const [viewMode, setViewMode] = useState<'focus' | 'full'>(initialViewMode);
  const [tocDrawerOpen, setTocDrawerOpen] = useState(false);
  const [fitMode, setFitMode] = useState<DynamicFitMode>(() => initialFitMode ?? loadStoredFitMode());
  const [sectionStream, setSectionStream] = useState<SectionBlockStreamResponse | null>(null);
  const [viewportTick, setViewportTick] = useState(0);
  const pendingEdgeRef = useRef<'start' | 'end' | null>(null);
  const lastPushedWindowKeyRef = useRef<string | null>(null);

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
    if (disableNetwork || initialQuickPins !== undefined || !auth?.authenticated) return;
    adminApi
      .getQuickPins()
      .then(setQuickPins)
      .catch(() => {});
  }, [disableNetwork, initialQuickPins, auth?.authenticated, state?.showInstructions, state?.showSilentPrayers]);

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

  // Watch Admin viewport resizes / orientation changes when dynamic pagination is active
  useEffect(() => {
    if (fitMode === 'fixed') return;
    let timer: number | undefined;
    const onResize = () => {
      window.clearTimeout(timer);
      timer = window.setTimeout(() => setViewportTick((t) => t + 1), 160);
    };
    window.addEventListener('resize', onResize);
    return () => {
      window.clearTimeout(timer);
      window.removeEventListener('resize', onResize);
    };
  }, [fitMode]);

  const activeSectionId = state?.chunk?.sectionId ?? null;

  // Load ordered multi-role block stream for the active section when Dynamic mode is enabled
  useEffect(() => {
    if (disableNetwork || fitMode === 'fixed' || !auth?.authenticated || !activeSectionId) {
      setSectionStream(null);
      return;
    }

    let cancelled = false;
    adminApi
      .getSectionStream(activeSectionId)
      .then((stream) => {
        if (!cancelled) {
          setSectionStream(stream);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setSectionStream(null);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [
    disableNetwork,
    fitMode,
    auth?.authenticated,
    activeSectionId,
    state?.showSilentPrayers,
    state?.showInstructions,
    state?.copticDateOverride,
    state?.seasonOverride,
    state?.dayOfWeekOverride,
    state?.useVespersNextDay,
    state?.activePlaylistId
  ]);

  const dynamicPages = useMemo(() => {
    if (fitMode === 'fixed' || !sectionStream || sectionStream.blocks.length === 0) {
      return [];
    }
    const stageEl =
      viewMode === 'focus' && typeof document !== 'undefined'
        ? document.querySelector<HTMLElement>('.cr-focus-preview-scroll')
        : null;
    const budget = getViewportBudget(fitMode, stageEl);
    const domMeasurer = createDomBlockMeasurer(sectionStream.blocks, sectionStream.columns, budget.widthPx);
    return paginateSectionBlocks(sectionStream.blocks, sectionStream.columns, budget, domMeasurer);
  }, [fitMode, sectionStream, viewportTick, viewMode]);

  const dynamicActive =
    !disableNetwork &&
    fitMode !== 'fixed' &&
    Boolean(sectionStream) &&
    sectionStream?.sectionId === activeSectionId &&
    dynamicPages.length > 0;

  const currentDynamicPageIndex = useMemo(() => {
    if (!dynamicActive || !sectionStream) return 0;
    if (state?.activeWindow && state.activeWindow.sectionId === sectionStream.sectionId) {
      return findPageIndexForBlock(dynamicPages, state.activeWindow.startBlockIndex);
    }
    return findPageIndexForChunk(dynamicPages, state?.chunk?.id);
  }, [dynamicActive, sectionStream, dynamicPages, state?.activeWindow, state?.chunk?.id]);

  // Leader automatically pushes the computed screen-fit window to the server so all congregation tablets stay in lockstep
  useEffect(() => {
    if (!dynamicActive || !auth?.isActiveController || !sectionStream) return;

    let targetIndex = currentDynamicPageIndex;
    if (pendingEdgeRef.current === 'end') {
      targetIndex = dynamicPages.length - 1;
      pendingEdgeRef.current = null;
    } else if (pendingEdgeRef.current === 'start') {
      targetIndex = 0;
      pendingEdgeRef.current = null;
    }

    const page = dynamicPages[targetIndex] ?? dynamicPages[0];
    if (!page) return;

    const serverWin = state?.activeWindow;
    const matchesServer =
      serverWin &&
      serverWin.sectionId === sectionStream.sectionId &&
      serverWin.startBlockIndex === page.startBlockIndex &&
      serverWin.endBlockIndex === page.endBlockIndex &&
      serverWin.pageIndex === page.pageIndex &&
      serverWin.totalPages === dynamicPages.length;

    const winKey = `${sectionStream.sectionId}:${page.startBlockIndex}:${page.endBlockIndex}:${page.pageIndex}:${dynamicPages.length}`;
    if (matchesServer) {
      lastPushedWindowKeyRef.current = winKey;
      return;
    }

    if (lastPushedWindowKeyRef.current === winKey) {
      return;
    }

    lastPushedWindowKeyRef.current = winKey;
    adminApi
      .setLiveWindow({
        sectionId: sectionStream.sectionId,
        startBlockIndex: page.startBlockIndex,
        endBlockIndex: page.endBlockIndex,
        pageIndex: page.pageIndex,
        totalPages: dynamicPages.length,
        sourceChunkId: page.sourceChunkId
      })
      .catch(() => {
        lastPushedWindowKeyRef.current = null;
      });
  }, [dynamicActive, auth?.isActiveController, sectionStream, dynamicPages, currentDynamicPageIndex, state?.activeWindow]);

  const handleChangeFitMode = (nextMode: DynamicFitMode) => {
    setFitMode(nextMode);
    saveStoredFitMode(nextMode);
    lastPushedWindowKeyRef.current = null;
    if (nextMode === 'fixed' && auth?.isActiveController && state?.chunk?.id && state.activeWindow) {
      void runAction(() => adminApi.navigate(state.chunk!.id));
    }
  };

  const handleNext = () => {
    if (dynamicActive && sectionStream) {
      if (currentDynamicPageIndex + 1 < dynamicPages.length) {
        const nextPage = dynamicPages[currentDynamicPageIndex + 1];
        const winKey = `${sectionStream.sectionId}:${nextPage.startBlockIndex}:${nextPage.endBlockIndex}:${nextPage.pageIndex}:${dynamicPages.length}`;
        lastPushedWindowKeyRef.current = winKey;
        void runAction(() =>
          adminApi.setLiveWindow({
            sectionId: sectionStream.sectionId,
            startBlockIndex: nextPage.startBlockIndex,
            endBlockIndex: nextPage.endBlockIndex,
            pageIndex: nextPage.pageIndex,
            totalPages: dynamicPages.length,
            sourceChunkId: nextPage.sourceChunkId
          })
        );
        return;
      }
      if (sectionStream.nextSectionFirstChunkId) {
        pendingEdgeRef.current = 'start';
        lastPushedWindowKeyRef.current = null;
        void runAction(() => adminApi.navigate(sectionStream.nextSectionFirstChunkId!));
        return;
      }
      return;
    }
    void runAction(() => adminApi.next());
  };

  const handlePrev = () => {
    if (dynamicActive && sectionStream) {
      if (currentDynamicPageIndex > 0) {
        const prevPage = dynamicPages[currentDynamicPageIndex - 1];
        const winKey = `${sectionStream.sectionId}:${prevPage.startBlockIndex}:${prevPage.endBlockIndex}:${prevPage.pageIndex}:${dynamicPages.length}`;
        lastPushedWindowKeyRef.current = winKey;
        void runAction(() =>
          adminApi.setLiveWindow({
            sectionId: sectionStream.sectionId,
            startBlockIndex: prevPage.startBlockIndex,
            endBlockIndex: prevPage.endBlockIndex,
            pageIndex: prevPage.pageIndex,
            totalPages: dynamicPages.length,
            sourceChunkId: prevPage.sourceChunkId
          })
        );
        return;
      }
      if (sectionStream.prevSectionFirstChunkId) {
        pendingEdgeRef.current = 'end';
        lastPushedWindowKeyRef.current = null;
        void runAction(() => adminApi.navigate(sectionStream.prevSectionFirstChunkId!));
        return;
      }
      return;
    }
    void runAction(() => adminApi.prev());
  };

  const canGoPrev = dynamicActive
    ? currentDynamicPageIndex > 0 || Boolean(sectionStream?.prevSectionFirstChunkId)
    : Boolean(state?.prevChunkId);
  const canGoNext = dynamicActive
    ? currentDynamicPageIndex + 1 < dynamicPages.length || Boolean(sectionStream?.nextSectionFirstChunkId)
    : Boolean(state?.nextChunkId);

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
        setJumpHistory((prev) => [...prev.slice(-19), { chunkId: currentId, playlistId: state?.activePlaylistId ?? null }]);
      }
      await adminApi.navigate(targetChunkId);
      setMobilePane('deck');
    });

  const handleJumpToSection = (sectionId: string) =>
    void runAction(async () => {
      const first = await adminApi.getSectionFirstChunk(sectionId);
      const currentId = state?.chunk?.id;
      if (currentId && currentId !== first.chunkId) {
        setJumpHistory((prev) => [...prev.slice(-19), { chunkId: currentId, playlistId: state?.activePlaylistId ?? null }]);
      }
      // If a playlist was active, temporarily pause it so Next/Prev walks through the linked book/section cleanly
      if (state?.activePlaylistId) {
        await adminApi.setActivePlaylist(null, false);
      }
      await adminApi.navigate(first.chunkId);
      setMobilePane('deck');
    });

  const handleStartBookFlow = (bookId: string) =>
    void runAction(async () => {
      await adminApi.startBookFlow(bookId);
      setMobilePane('deck');
    });

  const handleReturn = () => {
    if (jumpHistory.length === 0) return;
    const entry = jumpHistory[jumpHistory.length - 1];
    setJumpHistory((prev) => prev.slice(0, -1));
    void runAction(async () => {
      if (entry.playlistId && entry.playlistId !== state?.activePlaylistId) {
        await adminApi.setActivePlaylist(entry.playlistId, false);
      }
      await adminApi.navigate(entry.chunkId);
    });
  };

  const handleToggleMode = () => {
    const nextMode = state?.mode === 'Standby' ? 'Reading' : 'Standby';
    void runAction(() => adminApi.setMode(nextMode));
  };

  const handleToggleTheme = () => {
    const nextTheme = state?.theme === 'warm-light' ? 'warm-dark' : 'warm-light';
    void runAction(() => adminApi.setTheme(nextTheme));
  };

  const handleToggleSilentPrayers = () => {
    const nextShow = !Boolean(state?.showSilentPrayers);
    void runAction(() => adminApi.setShowSilentPrayers(nextShow));
  };

  const handleToggleInstructions = () => {
    const nextShow = !Boolean(state?.showInstructions);
    void runAction(() => adminApi.setShowInstructions(nextShow));
  };

  const handleUpdateCalendar = (
    copticDateOverride: string | null,
    useVespersNextDay: boolean,
    seasonOverride?: string | null,
    dayOfWeekOverride?: string | null
  ) => {
    void runAction(() =>
      adminApi.setCalendarOverride(copticDateOverride, useVespersNextDay, seasonOverride, dayOfWeekOverride)
    );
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

  const quickTocDrawer = (
    <QuickTocDrawer
      isOpen={tocDrawerOpen}
      onClose={() => setTocDrawerOpen(false)}
      activeBookId={state?.bookId}
      activeBookTitle={state?.bookTitle?.en}
      activeChunkId={state?.chunk?.id}
      copticDateOverride={state?.copticDateOverride}
      seasonOverride={state?.seasonOverride}
      dayOfWeekOverride={state?.dayOfWeekOverride}
      useVespersNextDay={Boolean(state?.useVespersNextDay)}
      showInstructions={Boolean(state?.showInstructions)}
      canControl={canControl}
      busy={busy}
      onSelectChunk={handleJumpToChunk}
      onStartBookFlow={handleStartBookFlow}
      initialBooks={initialBooks}
      initialToc={initialToc}
      initialReadings={initialReadings}
      disableNetwork={disableNetwork}
    />
  );

  if (viewMode === 'focus') {
    return (
      <>
        <AdminFocusView
          auth={auth}
          state={state}
          readerCount={readerCount}
          connectionStatus={status}
          canControl={canControl}
          busy={busy}
          notice={notice}
          onDismissNotice={() => setNotice(null)}
          onPrev={handlePrev}
          onNext={handleNext}
          canGoPrev={canGoPrev}
          canGoNext={canGoNext}
          onPrevSection={() => {
            pendingEdgeRef.current = 'start';
            lastPushedWindowKeyRef.current = null;
            void runAction(() => adminApi.prevSection());
          }}
          onNextSection={() => {
            pendingEdgeRef.current = 'start';
            lastPushedWindowKeyRef.current = null;
            void runAction(() => adminApi.nextSection());
          }}
          fitMode={fitMode}
          onChangeFitMode={handleChangeFitMode}
          onTakeOver={handleTakeOver}
          onOpenToc={() => setTocDrawerOpen(true)}
          onOpenFullView={() => {
            setTocDrawerOpen(false);
            setViewMode('full');
          }}
          onSelectDayOfWeek={(dow) =>
            handleUpdateCalendar(
              state?.copticDateOverride ?? null,
              Boolean(state?.useVespersNextDay),
              state?.seasonOverride ?? null,
              dow
            )
          }
          jumpBackCount={jumpHistory.length}
          onReturn={handleReturn}
          onJumpToSection={handleJumpToSection}
        />
        {quickTocDrawer}
      </>
    );
  }

  return (
    <div className="cr-admin-root" data-testid="admin-workspace" data-view="full">
      <AdminStatusBanner
        auth={auth}
        readerCount={readerCount}
        connectionStatus={status}
        busy={busy}
        onTakeOver={handleTakeOver}
        onLogout={handleLogout}
        onOpenToc={() => setTocDrawerOpen(true)}
        onEnterFocusMode={() => {
          setTocDrawerOpen(false);
          setViewMode('focus');
        }}
      />

      <CopticCalendarBar
        liturgicalDay={state?.liturgicalDay}
        copticDateOverride={state?.copticDateOverride}
        seasonOverride={state?.seasonOverride}
        dayOfWeekOverride={state?.dayOfWeekOverride}
        useVespersNextDay={Boolean(state?.useVespersNextDay)}
        canControl={canControl}
        busy={busy}
        disableNetwork={disableNetwork}
        onUpdateCalendar={handleUpdateCalendar}
      />

      {notice && (
        <div className="cr-admin-notice" role="status" data-testid="admin-notice">
          <span>{notice}</span>
          <button type="button" className="cr-btn-link" onClick={() => setNotice(null)}>
            Dismiss
          </button>
        </div>
      )}

      {/* Mobile Pane Switcher (<960px) */}
      <div className="cr-mobile-switcher" role="tablist" aria-label="Workspace view">
        <button
          type="button"
          className={`cr-mobile-tab ${mobilePane === 'deck' ? 'is-active' : ''}`}
          onClick={() => setMobilePane('deck')}
        >
          Live Deck
        </button>
        <button
          type="button"
          className={`cr-mobile-tab ${mobilePane === 'nav' && navTab === 'toc' ? 'is-active' : ''}`}
          onClick={() => {
            setNavTab('toc');
            setMobilePane('nav');
          }}
        >
          Books &amp; TOC
        </button>
        <button
          type="button"
          className={`cr-mobile-tab ${mobilePane === 'nav' && navTab === 'search' ? 'is-active' : ''}`}
          onClick={() => {
            setNavTab('search');
            setMobilePane('nav');
          }}
        >
          Search
        </button>
      </div>

      <main className={`cr-admin-layout cr-mobile-show-${mobilePane}`}>
        <div className="cr-admin-sidebar-col">
          <TocAndSearchPanel
            activeTab={navTab}
            onTabChange={setNavTab}
            activeBookId={state?.bookId}
            activeChunkId={state?.chunk?.id}
            copticDateOverride={state?.copticDateOverride}
            seasonOverride={state?.seasonOverride}
            dayOfWeekOverride={state?.dayOfWeekOverride}
            useVespersNextDay={Boolean(state?.useVespersNextDay)}
            showInstructions={Boolean(state?.showInstructions)}
            canControl={canControl}
            busy={busy}
            onSelectChunk={handleJumpToChunk}
            onStartBookFlow={handleStartBookFlow}
            initialBooks={initialBooks}
            initialToc={initialToc}
            initialReadings={initialReadings}
            disableNetwork={disableNetwork}
          />
        </div>

        <div className="cr-admin-deck-col">
          {state?.activePlaylistId && (
            <div className="cr-active-playlist-bar" data-testid="active-playlist-bar">
              <span>
                🎵 Active Playlist: <strong>{state.activePlaylistName || state.activePlaylistId}</strong>
              </span>
              <button
                type="button"
                className="cr-btn cr-btn-sm cr-btn-ghost"
                disabled={!canControl || busy}
                onClick={() => void runAction(() => adminApi.setActivePlaylist(null, false))}
                data-testid="exit-playlist-btn"
              >
                Exit Playlist
              </button>
            </div>
          )}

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
            onPrev={handlePrev}
            onNext={handleNext}
            canGoPrev={canGoPrev}
            canGoNext={canGoNext}
            onPrevSection={() => {
              pendingEdgeRef.current = 'start';
              lastPushedWindowKeyRef.current = null;
              void runAction(() => adminApi.prevSection());
            }}
            onNextSection={() => {
              pendingEdgeRef.current = 'start';
              lastPushedWindowKeyRef.current = null;
              void runAction(() => adminApi.nextSection());
            }}
            fitMode={fitMode}
            onChangeFitMode={handleChangeFitMode}
            onReturn={handleReturn}
            onJumpToChunk={handleJumpToChunk}
            onJumpToSection={handleJumpToSection}
            onToggleMode={handleToggleMode}
            onToggleTheme={handleToggleTheme}
            onToggleSilentPrayers={handleToggleSilentPrayers}
            onToggleInstructions={handleToggleInstructions}
            onOverrideVariable={handleOverrideVariable}
          />
        </div>
      </main>
      {quickTocDrawer}
    </div>
  );
}
