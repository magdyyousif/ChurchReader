import { Route, Routes } from 'react-router-dom';
import { ReaderPage } from './pages/ReaderPage';

function AdminPlaceholder() {
  return (
    <main className="cr-shell" data-testid="admin-shell">
      <div className="cr-card">
        <p className="cr-eyebrow">ChurchReader</p>
        <h1>Admin Controller</h1>
        <p className="cr-muted">Controller workspace initializing…</p>
      </div>
    </main>
  );
}

export function App() {
  return (
    <Routes>
      <Route path="/" element={<ReaderPage />} />
      <Route path="/admin/*" element={<AdminPlaceholder />} />
    </Routes>
  );
}
