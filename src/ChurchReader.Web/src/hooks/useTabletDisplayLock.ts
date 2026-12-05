import { useCallback, useEffect, useRef, useState } from 'react';

interface FullscreenDocument extends Document {
  webkitFullscreenElement?: Element | null;
  webkitExitFullscreen?: () => Promise<void> | void;
  webkitFullscreenEnabled?: boolean;
}

interface FullscreenElement extends HTMLElement {
  webkitRequestFullscreen?: () => Promise<void> | void;
}

export type WakeLockMode = 'none' | 'native' | 'video-fallback';

export interface TabletDisplayLockState {
  isFullscreen: boolean;
  isStandalonePwa: boolean;
  canFullscreen: boolean;
  wakeLockMode: WakeLockMode;
  isWakeLocked: boolean;
  enterFullscreen: () => Promise<boolean>;
  exitFullscreen: () => Promise<void>;
  toggleFullscreen: () => Promise<void>;
  engageWakeLock: () => Promise<WakeLockMode>;
}

function detectStandalonePwa(): boolean {
  if (typeof window === 'undefined') return false;
  try {
    if (window.matchMedia?.('(display-mode: fullscreen)').matches) return true;
    if (window.matchMedia?.('(display-mode: standalone)').matches) return true;
  } catch {
    // Ignore matchMedia errors in headless / jsdom environments
  }
  return Boolean((window.navigator as { standalone?: boolean }).standalone);
}

function getFullscreenElement(): Element | null {
  if (typeof document === 'undefined') return null;
  const doc = document as FullscreenDocument;
  return doc.fullscreenElement ?? doc.webkitFullscreenElement ?? null;
}

function detectCanFullscreen(): boolean {
  if (typeof document === 'undefined') return false;
  const doc = document as FullscreenDocument;
  const root = document.documentElement as FullscreenElement;
  const hasRequest =
    typeof root.requestFullscreen === 'function' ||
    typeof root.webkitRequestFullscreen === 'function';
  if (!hasRequest) return false;
  if (doc.fullscreenEnabled === false && doc.webkitFullscreenEnabled !== true) {
    return false;
  }
  return true;
}

/**
 * Keeps congregation tablet screens awake (Screen Wake Lock API with silent
 * canvas-video fallback for plain HTTP church LANs) and manages browser
 * Full Screen mode.
 */
export function useTabletDisplayLock(options?: { enabled?: boolean }): TabletDisplayLockState {
  const enabled = options?.enabled ?? true;
  const [isStandalonePwa] = useState<boolean>(() => detectStandalonePwa());
  const [canFullscreen] = useState<boolean>(() => detectCanFullscreen());
  const [isFullscreen, setIsFullscreen] = useState<boolean>(
    () => Boolean(getFullscreenElement()) || detectStandalonePwa()
  );
  const [wakeLockMode, setWakeLockMode] = useState<WakeLockMode>('none');

  const sentinelRef = useRef<WakeLockSentinel | null>(null);
  const videoRef = useRef<HTMLVideoElement | null>(null);
  const canvasTimerRef = useRef<number | null>(null);
  const wakeLockModeRef = useRef<WakeLockMode>('none');

  const updateWakeLockMode = useCallback((mode: WakeLockMode) => {
    wakeLockModeRef.current = mode;
    setWakeLockMode(mode);
  }, []);

  const stopVideoFallback = useCallback(() => {
    if (canvasTimerRef.current !== null) {
      window.clearInterval(canvasTimerRef.current);
      canvasTimerRef.current = null;
    }
    const video = videoRef.current;
    if (video) {
      try {
        video.pause();
        const stream = video.srcObject as MediaStream | null;
        stream?.getTracks().forEach((t) => t.stop());
        video.srcObject = null;
        video.remove();
      } catch {
        // Ignore cleanup errors
      }
      videoRef.current = null;
    }
  }, []);

  const startVideoFallback = useCallback(async (): Promise<boolean> => {
    if (typeof document === 'undefined') return false;
    try {
      let video = videoRef.current;
      if (!video) {
        const canvas = document.createElement('canvas');
        canvas.width = 2;
        canvas.height = 2;
        if (typeof canvas.captureStream !== 'function') {
          return false;
        }
        const ctx = canvas.getContext('2d');
        let toggle = false;
        const paint = () => {
          if (!ctx) return;
          ctx.fillStyle = toggle ? '#010101' : '#000000';
          ctx.fillRect(0, 0, 2, 2);
          toggle = !toggle;
        };
        paint();

        const stream = canvas.captureStream(1);
        video = document.createElement('video');
        video.muted = true;
        video.playsInline = true;
        video.loop = true;
        video.setAttribute('playsinline', '');
        video.setAttribute('muted', '');
        video.setAttribute('aria-hidden', 'true');
        video.tabIndex = -1;
        // Keep tiny non-zero opacity so Android Chrome does not suspend media playback
        video.style.position = 'fixed';
        video.style.top = '0';
        video.style.left = '0';
        video.style.width = '1px';
        video.style.height = '1px';
        video.style.opacity = '0.001';
        video.style.pointerEvents = 'none';
        video.style.zIndex = '-1';
        video.srcObject = stream;
        document.body.appendChild(video);
        videoRef.current = video;

        canvasTimerRef.current = window.setInterval(paint, 15_000);
      }

      const playPromise = video.play();
      if (playPromise && typeof playPromise.then === 'function') {
        await playPromise;
      }
      updateWakeLockMode('video-fallback');
      return true;
    } catch {
      stopVideoFallback();
      return false;
    }
  }, [stopVideoFallback, updateWakeLockMode]);

  const engageWakeLock = useCallback(async (): Promise<WakeLockMode> => {
    if (!enabled || typeof document === 'undefined') return 'none';
    if (document.visibilityState === 'hidden') return wakeLockModeRef.current;

    // Already holding an active native lock
    if (sentinelRef.current && !sentinelRef.current.released) {
      updateWakeLockMode('native');
      return 'native';
    }

    // 1. Primary: Native Screen Wake Lock API (HTTPS, localhost, or secure PWA)
    const wakeLockApi = (navigator as { wakeLock?: WakeLock }).wakeLock;
    if (wakeLockApi && typeof wakeLockApi.request === 'function') {
      try {
        const sentinel = await wakeLockApi.request('screen');
        sentinelRef.current = sentinel;
        stopVideoFallback();
        sentinel.addEventListener?.('release', () => {
          sentinelRef.current = null;
          if (wakeLockModeRef.current === 'native') {
            updateWakeLockMode('none');
          }
        });
        updateWakeLockMode('native');
        return 'native';
      } catch {
        // Fall through to plain-HTTP video fallback (e.g. LAN http://192.168.x.x:5000)
      }
    }

    // 2. Fallback: Silent 1px canvas stream video keeps Android/iOS awake over plain HTTP
    const ok = await startVideoFallback();
    return ok ? 'video-fallback' : 'none';
  }, [enabled, startVideoFallback, stopVideoFallback, updateWakeLockMode]);

  const enterFullscreen = useCallback(async (): Promise<boolean> => {
    if (typeof document === 'undefined') return false;
    void engageWakeLock();

    if (getFullscreenElement() || isStandalonePwa) {
      setIsFullscreen(true);
      return true;
    }

    const root = document.documentElement as FullscreenElement;
    try {
      if (typeof root.requestFullscreen === 'function') {
        try {
          await root.requestFullscreen({ navigationUI: 'hide' });
        } catch {
          await root.requestFullscreen();
        }
        setIsFullscreen(true);
        return true;
      }
      if (typeof root.webkitRequestFullscreen === 'function') {
        await root.webkitRequestFullscreen();
        setIsFullscreen(true);
        return true;
      }
    } catch {
      // Browser rejected fullscreen (e.g., not triggered by user gesture)
    }
    return false;
  }, [engageWakeLock, isStandalonePwa]);

  const exitFullscreen = useCallback(async (): Promise<void> => {
    if (typeof document === 'undefined') return;
    const doc = document as FullscreenDocument;
    try {
      if (doc.fullscreenElement && typeof doc.exitFullscreen === 'function') {
        await doc.exitFullscreen();
      } else if (doc.webkitFullscreenElement && typeof doc.webkitExitFullscreen === 'function') {
        await doc.webkitExitFullscreen();
      }
    } catch {
      // Ignore exit errors
    }
    setIsFullscreen(Boolean(getFullscreenElement()) || isStandalonePwa);
  }, [isStandalonePwa]);

  const toggleFullscreen = useCallback(async (): Promise<void> => {
    if (getFullscreenElement()) {
      await exitFullscreen();
    } else {
      await enterFullscreen();
    }
  }, [enterFullscreen, exitFullscreen]);

  // Keep fullscreen state synchronized when user exits via swipe / Esc key
  useEffect(() => {
    if (typeof document === 'undefined') return;
    const syncFullscreen = () => {
      setIsFullscreen(Boolean(getFullscreenElement()) || isStandalonePwa);
    };
    document.addEventListener('fullscreenchange', syncFullscreen);
    document.addEventListener('webkitfullscreenchange', syncFullscreen);
    return () => {
      document.removeEventListener('fullscreenchange', syncFullscreen);
      document.removeEventListener('webkitfullscreenchange', syncFullscreen);
    };
  }, [isStandalonePwa]);

  // Request Wake Lock on mount, re-acquire on visibility return & first user gesture
  useEffect(() => {
    if (!enabled || typeof document === 'undefined') return;

    void engageWakeLock();

    const handleVisibilityChange = () => {
      if (document.visibilityState === 'visible') {
        void engageWakeLock();
      }
    };

    const handleFirstGesture = () => {
      if (wakeLockModeRef.current === 'none') {
        void engageWakeLock();
      }
    };

    document.addEventListener('visibilitychange', handleVisibilityChange);
    window.addEventListener('pointerdown', handleFirstGesture, { passive: true });
    window.addEventListener('keydown', handleFirstGesture, { passive: true });

    return () => {
      document.removeEventListener('visibilitychange', handleVisibilityChange);
      window.removeEventListener('pointerdown', handleFirstGesture);
      window.removeEventListener('keydown', handleFirstGesture);

      if (sentinelRef.current) {
        const s = sentinelRef.current;
        sentinelRef.current = null;
        void s.release().catch(() => {});
      }
      stopVideoFallback();
      updateWakeLockMode('none');
    };
  }, [enabled, engageWakeLock, stopVideoFallback, updateWakeLockMode]);

  return {
    isFullscreen,
    isStandalonePwa,
    canFullscreen,
    wakeLockMode,
    isWakeLocked: wakeLockMode !== 'none',
    enterFullscreen,
    exitFullscreen,
    toggleFullscreen,
    engageWakeLock
  };
}
