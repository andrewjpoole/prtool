import { useCallback, useEffect, useRef, useState } from 'react';
import { describeError, fetchStories, type ApiError } from '../lib/api';
import { groupByPr, confirmString, type PrRef } from '../lib/remove';
import { storyPath } from '../lib/route';
import type { StoryRef } from '../lib/types';
import { BookmarksPanel } from './Bookmarks';
import { Link } from './Link';
import { RemoveDialog } from './RemoveDialog';

type State = { s: 'loading' } | { s: 'error'; error: ApiError } | { s: 'ok'; stories: StoryRef[] };

function CopyCommand({ label, command }: { label: string; command: string }) {
  const [copied, setCopied] = useState<'no' | 'yes' | 'failed'>('no');
  const copy = () => {
    const write = navigator.clipboard?.writeText(command);
    if (!write) return setCopied('failed');
    write.then(
      () => setCopied('yes'),
      () => setCopied('failed'),
    );
  };
  return (
    <div className="copy-cmd">
      <pre className="cmd" tabIndex={0} aria-label={label}>
        <code>{command}</code>
      </pre>
      <button type="button" onClick={copy} aria-label={`Copy: ${label}`}>
        Copy
      </button>{' '}
      <span className="muted" aria-live="polite">
        {copied === 'yes' ? 'Copied.' : copied === 'failed' ? 'Could not copy; select the text and copy it.' : ''}
      </span>
    </div>
  );
}

/** How a story gets here. The viewer never fetches and never writes stories. */
function AddStory() {
  return (
    <details className="add-story" open>
      <summary>Add a story</summary>
      <ol>
        <li>
          Fetch the PR (replace with yours):
          <CopyCommand label="Fetch command" command="prtool fetch owner/repo#123" />
        </li>
        <li>
          Ask your agent (Claude Code or Copilot) to write the story with the author prompt, <code>prompts/retro-author.md</code> (setup in <code>prompts/README.md</code>):
          <CopyCommand label="Agent request" command="Follow prompts/retro-author.md to write a story for owner/repo#123" />
        </li>
        <li>Reload this page. The story appears below.</li>
      </ol>
    </details>
  );
}

export function IndexPage() {
  const [state, setState] = useState<State>({ s: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const [removing, setRemoving] = useState<PrRef | null>(null);
  const [announce, setAnnounce] = useState('');
  const [focusTick, setFocusTick] = useState(0);
  const heading = useRef<HTMLHeadingElement>(null);
  const opener = useRef<HTMLElement | null>(null);
  const retry = useCallback(() => {
    setState({ s: 'loading' });
    setAttempt((n) => n + 1);
  }, []);

  useEffect(() => {
    document.title = 'Stories · prtool';
    let live = true;
    void fetchStories().then((r) => {
      if (live) setState(r.ok ? { s: 'ok', stories: r.data.stories ?? [] } : { s: 'error', error: r.error });
    });
    return () => {
      live = false;
    };
  }, [attempt]);

  const done = (pr: PrRef, gone: boolean) => {
    const name = confirmString(pr);
    setRemoving(null);
    setState((s) => (s.s === 'ok' ? { s: 'ok', stories: s.stories.filter((x) => confirmString(x) !== name) } : s));
    setAnnounce(gone ? `${name} was already gone.` : `Deleted ${name}.`);
    setFocusTick((n) => n + 1);
    // The server is the truth: refresh the list.
    void fetchStories().then((r) => r.ok && setState({ s: 'ok', stories: r.data.stories ?? [] }));
  };

  // After a removal the dialog is gone from the DOM; only then can focus move.
  useEffect(() => {
    if (focusTick > 0) heading.current?.focus();
  }, [focusTick]);

  const groups = state.s === 'ok' ? groupByPr(state.stories) : [];
  return (
    <main className="page-message">
      <h1 tabIndex={-1} ref={heading}>
        Stories
      </h1>
      <p className="sr-only" role="status" aria-live="polite">
        {announce}
      </p>
      <AddStory />
      <BookmarksPanel reload={attempt} />
      {state.s === 'loading' && <p role="status">Loading stories…</p>}
      {state.s === 'error' && (
        <div role="alert" className="notice notice-error">
          <p>{describeError(state.error)}</p>
          <button type="button" onClick={retry}>
            Retry
          </button>
        </div>
      )}
      {state.s === 'ok' && state.stories.length === 0 && <p>No stories yet. Add one as described above.</p>}
      {state.s === 'ok' && groups.length > 0 && (
        <ul className="story-list">
          {groups.map((g) => (
            <li key={g.key} className="pr-row">
              <div className="pr-files">
                {g.files.map((r) => (
                  <div key={storyPath(r)}>
                    <Link to={storyPath(r)}>
                      {r.owner}/{r.repo}#{r.number}
                    </Link>{' '}
                    <span className="muted">{r.file}</span>
                  </div>
                ))}
              </div>
              <button
                type="button"
                className="remove-btn"
                aria-label={`Remove ${g.key}`}
                onClick={(e) => {
                  opener.current = e.currentTarget;
                  setRemoving(g.ref);
                }}
              >
                Remove
              </button>
            </li>
          ))}
        </ul>
      )}
      {removing && (
        <RemoveDialog
          pr={removing}
          onCancel={() => {
            setRemoving(null);
            // Focus can return only once the modal is gone.
            setTimeout(() => opener.current?.focus(), 0);
          }}
          onDone={(o) => done(removing, o.kind === 'gone')}
        />
      )}
    </main>
  );
}
