import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './App';
import './styles/base.css';
import './styles/layout.css';
import './styles/rail.css';
import './styles/card.css';
import './styles/markdown.css';
import './styles/tokens.css';
import './styles/overlay.css';
import './styles/trail.css';
import './styles/ranges.css';
import './styles/md.css';
import './styles/stats.css';
import './styles/bookmarks.css';
import './styles/comments.css';

const root = document.getElementById('root');
if (root) {
  createRoot(root).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
}
