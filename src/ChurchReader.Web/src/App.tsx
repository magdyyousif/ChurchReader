import { Route, Routes } from 'react-router-dom';

function ReaderPlaceholder() {
  return (
    <main className="cr-shell" data-testid="reader-shell">
      <div className="cr-card">
        <p className="cr-eyebrow">ChurchReader</p>
        <h1>Congregation Reader</h1>
        <p className="cr-muted">Waiting for live service connection…</p>
      </div>
    </main>
  );
}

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
      <Route path="/" element={<ReaderPlaceholder />} />
      <Route path="/admin/*" element={<AdminPlaceholder />} />
    </Routes>
  );
}
