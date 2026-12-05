import { Route, Routes } from 'react-router-dom';
import { AdminPage } from './pages/AdminPage';
import { PlaylistsPage } from './pages/PlaylistsPage';
import { ReaderPage } from './pages/ReaderPage';

export function App() {
  return (
    <Routes>
      <Route path="/" element={<ReaderPage />} />
      <Route path="/admin" element={<AdminPage />} />
      <Route path="/admin/playlists" element={<PlaylistsPage />} />
      <Route path="/admin/*" element={<AdminPage />} />
    </Routes>
  );
}
