import { useEffect, useRef, useState } from 'react';
import * as signalR from '@microsoft/signalr';
import type { ControlTransferEvent, LiveStatePayload } from '../types/live';

export type ConnectionStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

export function shouldAcceptRevision(currentRevision: number, incomingRevision: number): boolean {
  return incomingRevision > currentRevision;
}

export function createJitteredRetryPolicy(): signalR.IRetryPolicy {
  return {
    nextRetryDelayInMilliseconds(retryContext: signalR.RetryContext): number {
      const attempt = retryContext.previousRetryCount;
      // Randomized jittered backoff (0.5–2s, 2–5s, 5–10s) to prevent 50-tablet thundering herd
      if (attempt === 0) return 500 + Math.floor(Math.random() * 1500);
      if (attempt === 1) return 2000 + Math.floor(Math.random() * 3000);
      return 5000 + Math.floor(Math.random() * 5000);
    }
  };
}

interface UseLiveReaderOptions {
  role?: 'reader' | 'admin';
  onControlTransferred?: (ev: ControlTransferEvent) => void;
  initialState?: LiveStatePayload | null;
  disableNetwork?: boolean;
}

export function useLiveReader(options: UseLiveReaderOptions = {}) {
  const { role = 'reader', onControlTransferred, initialState = null, disableNetwork = false } = options;
  const [state, setState] = useState<LiveStatePayload | null>(initialState);
  const [readerCount, setReaderCount] = useState<number>(initialState?.connectedReaderCount ?? 0);
  const [status, setStatus] = useState<ConnectionStatus>(disableNetwork ? 'connected' : 'connecting');

  const lastRevisionRef = useRef<number>(initialState?.revision ?? -1);
  const transferCallbackRef = useRef(onControlTransferred);
  transferCallbackRef.current = onControlTransferred;

  useEffect(() => {
    if (initialState && shouldAcceptRevision(lastRevisionRef.current, initialState.revision)) {
      lastRevisionRef.current = initialState.revision;
      setState(initialState);
      setReaderCount(initialState.connectedReaderCount);
    }
  }, [initialState]);

  useEffect(() => {
    if (disableNetwork) return;

    let cancelled = false;
    const hubUrl = role === 'admin' ? '/hubs/reader?role=admin' : '/hubs/reader';

    const applySnapshot = (payload: LiveStatePayload) => {
      if (cancelled) return;
      if (!shouldAcceptRevision(lastRevisionRef.current, payload.revision)) {
        return;
      }
      lastRevisionRef.current = payload.revision;
      setState(payload);
      setReaderCount(payload.connectedReaderCount);
    };

    const connection = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl)
      .withAutomaticReconnect(createJitteredRetryPolicy())
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    connection.on('LiveStateUpdated', applySnapshot);
    connection.on('ReaderCountUpdated', (count: number) => {
      if (!cancelled) setReaderCount(count);
    });
    connection.on('ControlTransferred', (ev: ControlTransferEvent) => {
      if (!cancelled) transferCallbackRef.current?.(ev);
    });

    connection.onreconnecting(() => {
      if (!cancelled) setStatus('reconnecting');
    });
    connection.onreconnected(() => {
      if (!cancelled) setStatus('connected');
    });
    connection.onclose(() => {
      if (!cancelled) setStatus('disconnected');
    });

    // Initial HTTP fallback hydrate so fast paint works even before WS finishes handshake
    fetch('/api/live')
      .then((res) => (res.ok ? (res.json() as Promise<LiveStatePayload>) : null))
      .then((snap) => {
        if (snap) applySnapshot(snap);
      })
      .catch(() => {});

    const startConnection = async () => {
      try {
        await connection.start();
        if (!cancelled) setStatus('connected');
      } catch {
        if (!cancelled) {
          setStatus('reconnecting');
          const delay = 1500 + Math.floor(Math.random() * 2500);
          setTimeout(() => {
            if (!cancelled) void startConnection();
          }, delay);
        }
      }
    };

    void startConnection();

    return () => {
      cancelled = true;
      void connection.stop();
    };
  }, [role, disableNetwork]);

  return { state, readerCount, status };
}
