import { forwardRef } from 'react';
import { githubPrUrl } from '../lib/github';
import { percent } from '../lib/model';
import type { StoryPayload } from '../lib/types';
import { Link } from './Link';
import { Markdown } from './Markdown';
import { MarkersToggle } from './Markers';
import { CommentsBar } from './CommentsPanel';

interface Props {
  story: StoryPayload;
  done: number;
  total: number;
  hide: boolean;
  onHide: () => void;
  onAll: (to: boolean) => void;
  onHelp: () => void;
  wrap: boolean;
  onWrap: () => void;
  /** Present only when the story has rabbit holes. */
  markers?: { show: boolean; onToggle: () => void };
}

export const Header = forwardRef<HTMLElement, Props>(function Header({ story, done, total, hide, onHide, onAll, onHelp, wrap, onWrap, markers }, ref) {
  const pct = percent(done, total);
  const complete = total > 0 && done === total;
  const { pr, producer } = story;
  const ghUrl = githubPrUrl(pr.owner, pr.repo, pr.number);
  return (
    <header className="top" ref={ref}>
      <div className="top-row">
        <div className="title-block">
          <h1>{pr.title}</h1>
          <div className="meta">
            <Link to="/">← Stories</Link> · {pr.owner}/{pr.repo}#{pr.number} · {producer.kind} {producer.model} {producer.promptVersion}
          </div>
        </div>
        {ghUrl && (
          <a className="gh-btn" href={ghUrl} target="_blank" rel="noopener noreferrer" aria-label="Open in GitHub (opens in a new tab)">
            Open in GitHub <span aria-hidden="true">↗</span>
          </a>
        )}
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
        <CommentsBar />
        {markers && <MarkersToggle show={markers.show} onToggle={markers.onToggle} name="Rabbit hole markers" />}
        <button type="button" onClick={() => onAll(!complete)} disabled={total === 0}>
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
