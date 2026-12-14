import { Link } from 'react-router-dom';
import type { AuthStatusResponse } from '../api/adminApi';
import type { ConnectionStatus } from '../hooks/useLiveReader';

interface AdminStatusBannerProps {
  auth: AuthStatusResponse;
  readerCount: number;
  connectionStatus: ConnectionStatus;
  busy: boolean;
  onTakeOver: () => void;
  onLogout: () => void;
  onOpenToc?: () => void;
  onEnterFocusMode?: () => void;
}

export function AdminStatusBanner({
  auth,
  readerCount,
  connectionStatus,
  busy,
  onTakeOver,
  onLogout,
  onOpenToc,
  onEnterFocusMode
}: AdminStatusBannerProps) {
  const isActive = auth.isActiveController;

  return (
    <header
      className={`cr-admin-banner ${isActive ? 'cr-banner-active' : 'cr-banner-observe'}`}
      data-testid="admin-status-banner"
    >
      <div className="cr-banner-left">
        <span className="cr-status-pill" data-testid="controller-mode-pill">
          {isActive ? '● Active Controller' : '○ Observe Mode'}
        </span>
        <span className="cr-banner-who" data-testid="active-controller-name">
          {isActive
            ? `You (${auth.controllerName})`
            : auth.activeControllerName
              ? `Controlled by: ${auth.activeControllerName}`
              : 'No active controller'}
        </span>
      </div>

      <div className="cr-banner-right">
        <span className="cr-tablet-count" data-testid="tablet-count">
          {readerCount} {readerCount === 1 ? 'tablet' : 'tablets'}
        </span>
        {onOpenToc && (
          <button
            type="button"
            className="cr-btn cr-btn-sm cr-btn-toc-quick"
            onClick={onOpenToc}
            data-testid="full-open-toc-btn"
          >
            📖 Book TOC
          </button>
        )}
        {onEnterFocusMode && (
          <button
            type="button"
            className="cr-btn cr-btn-sm cr-btn-primary"
            onClick={onEnterFocusMode}
            data-testid="open-focus-mode-btn"
          >
            ⚡ Focus Mode
          </button>
        )}
        <Link to="/admin/playlists" className="cr-btn cr-btn-sm" data-testid="nav-playlists-link">
          Playlists
        </Link>
        <Link to="/admin/editor" className="cr-btn cr-btn-sm" data-testid="nav-editor-link">
          Editor
        </Link>
        <Link to="/admin/settings" className="cr-btn cr-btn-sm" data-testid="nav-settings-link">
          Settings
        </Link>
        {connectionStatus !== 'connected' && (
          <span className="cr-conn-warn" title="SignalR connection status">
            {connectionStatus}
          </span>
        )}
        {!isActive && (
          <button
            type="button"
            className="cr-btn cr-btn-warning"
            onClick={onTakeOver}
            disabled={busy}
            data-testid="take-over-btn"
          >
            Take Over Control
          </button>
        )}
        <button
          type="button"
          className="cr-btn cr-btn-ghost"
          onClick={onLogout}
          disabled={busy}
          data-testid="logout-btn"
        >
          Sign Out
        </button>
      </div>
    </header>
  );
}
