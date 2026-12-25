import { forwardRef } from 'react';
import { percent } from '../lib/model';
import type { ViewName } from '../lib/query';
import type { StoryPayload } from '../lib/types';
import { Link } from './Link';
import { Markdown } from './Markdown';

interface Props {
  story: StoryPayload;
  done: number;
  total: number;
  view: ViewName;
  hide: boolean;
  onView: (v: ViewName) => void;
  onHide: () => void;
  onAll: (to: boolean) => void;
  onHelp: () => void;
  railCollapsed: boolean;
  onRail: () => void;
  wrap: boolean;
  onWrap: () => void;
  editing: boolean;
  onEdit: () => void;
  draftCount: number;
  locked: boolean;
}

const TABS: { view: ViewName; label: string }[] = [
  { view: 'story', label: 'Story' },
  { view: 'files', label: 'Files' },
  { view: 'cat', label: 'Category' },
];

export const Header = forwardRef<HTMLElement, Props>(function Header({ story, done, total, view, hide, onView, onHide, onAll, onHelp, railCollapsed, onRail, wrap, onWrap, editing, onEdit, draftCount, locked }, ref) {
  const pct = percent(done, total);
  const complete = total > 0 && done === total;
  const { pr, producer } = story;
  return (
    <header className="top" ref={ref}>
      <div className="top-row">
        <div className="title-block">
          <h1>{pr.title}</h1>
          <div className="meta">
            <Link to="/">← Stories</Link> · {pr.owner}/{pr.repo}#{pr.number} · {producer.kind} {producer.model} {producer.promptVersion}
          </div>
        </div>
        <div className="seg" role="group" aria-label="View">
          {TABS.map((t) => (
            <button key={t.view} type="button" aria-pressed={view === t.view} onClick={() => onView(t.view)}>
              {t.label}
            </button>
          ))}
        </div>
      </div>
      <div className="top-row progress-row">
        <div className="progress-text" role="status" aria-live="polite">
          <strong>
            Reviewed {done} of {total}
          </strong>{' '}
          <span className="muted">({pct}%)</span>
        </div>
        <div className="bar" role="progressbar" aria-label="Review progress" aria-valuemin={0} aria-valuemax={total} aria-valuenow={done}>
          <div className={`bar-fill${complete ? ' done' : ''}`} style={{ width: `${pct}%` }} />
        </div>
        <button type="button" className="toggle-btn" aria-pressed={hide} onClick={onHide}>
          Hide reviewed
        </button>
        <button type="button" className="toggle-btn" aria-pressed={wrap} onClick={onWrap}>
          Wrap lines
        </button>
        <button type="button" className="toggle-btn" aria-pressed={editing} onClick={onEdit} title="Edit groups (e)">
          Edit groups{draftCount > 0 ? <span className="badge badge-draft"> {draftCount}</span> : null}
        </button>
        <button type="button" onClick={onRail} title="Hide or show the tree panel (b)">
          {railCollapsed ? 'Show tree' : 'Hide tree'}
        </button>
        <button type="button" onClick={() => onAll(!complete)} disabled={total === 0 || locked} title={locked ? 'Apply or discard your edits first' : undefined}>
          {complete ? 'Unmark everything' : 'Mark everything reviewed'}
        </button>
        <button type="button" className="icon-btn" onClick={onHelp} aria-label="Keyboard shortcuts" title="Keyboard shortcuts (?)">
          ?
        </button>
      </div>
      <details className="pr-panel">
        <summary>PR description and commits</summary>
        <div className="pr-panel-body">
          {pr.body && pr.body.trim() ? <Markdown source={pr.body} /> : <p className="muted">(no description)</p>}
          <h2 className="small-h">Commits ({pr.commits.length})</h2>
          {pr.commits.map((c) => (
            <div className="commit" key={c.sha}>
              <code>{c.sha.slice(0, 7)}</code>
              <pre className="prose">{c.message}</pre>
            </div>
          ))}
        </div>
      </details>
    </header>
  );
});
