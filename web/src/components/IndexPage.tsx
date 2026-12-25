import { useCallback, useEffect, useState } from 'react';
import { describeError, fetchStories, type ApiError } from '../lib/api';
import { storyPath } from '../lib/route';
import type { StoryRef } from '../lib/types';
import { Link } from './Link';

type State = { s: 'loading' } | { s: 'error'; error: ApiError } | { s: 'ok'; stories: StoryRef[] };

export function IndexPage() {
  const [state, setState] = useState<State>({ s: 'loading' });
  const [attempt, setAttempt] = useState(0);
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

  return (
    <main className="page-message">
      <h1>Stories</h1>
      {state.s === 'loading' && <p role="status">Loading stories…</p>}
      {state.s === 'error' && (
        <div role="alert" className="notice notice-error">
          <p>{describeError(state.error)}</p>
          <button type="button" onClick={retry}>
            Retry
          </button>
        </div>
      )}
      {state.s === 'ok' && state.stories.length === 0 && <p>No stories found. Run <code>prtool story</code> to make one.</p>}
      {state.s === 'ok' && state.stories.length > 0 && (
        <ul className="story-list">
          {state.stories.map((r) => (
            <li key={storyPath(r)}>
              <Link to={storyPath(r)}>
                {r.owner}/{r.repo}#{r.number}
              </Link>{' '}
              <span className="muted">{r.file}</span>
            </li>
          ))}
        </ul>
      )}
    </main>
  );
}
