import { useCallback, useEffect, useState } from 'react';
import { describeError, fetchStory, type ApiError } from '../lib/api';
import { storyPath, type Route } from '../lib/route';
import type { StoryPayload, StoryRef } from '../lib/types';
import { Link } from './Link';
import { Review } from './Review';

type State = { s: 'loading' } | { s: 'error'; error: ApiError } | { s: 'ok'; story: StoryPayload };

export function ReviewPage({ storyRef, route }: { storyRef: StoryRef; route: Extract<Route, { kind: 'story' | 'trail' | 'file' }> }) {
  const [state, setState] = useState<State>({ s: 'loading' });
  const [attempt, setAttempt] = useState(0);
  const retry = useCallback(() => {
    setState({ s: 'loading' });
    setAttempt((n) => n + 1);
  }, []);

  // The story is loaded once per story; moving between its pages (story, trail stops, file view) does not reload it.
  const key = storyPath(storyRef);
  useEffect(() => {
    let live = true;
    void fetchStory(storyRef).then((r) => {
      if (live) setState(r.ok ? { s: 'ok', story: r.data } : { s: 'error', error: r.error });
    });
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, attempt]);

  if (state.s === 'ok') return <Review story={state.story} storyRef={storyRef} route={route} />;
  return <LoadMessage state={state} onRetry={retry} />;
}

function LoadMessage({ state, onRetry }: { state: Exclude<State, { s: 'ok' }>; onRetry: () => void }) {
  useEffect(() => {
    document.title = 'prtool review';
  }, []);
  return (
    <main className="page-message">
      <p>
        <Link to="/">← Stories</Link>
      </p>
      {state.s === 'loading' && <p role="status">Loading story…</p>}
      {state.s === 'error' && state.error.kind === 'invalid' && (
        <div role="alert" className="notice notice-error">
          <h1>This story does not validate</h1>
          <p>It cannot be shown until these are fixed:</p>
          <ul>
            {state.error.violations.map((v, i) => (
              <li key={i}>{v}</li>
            ))}
          </ul>
        </div>
      )}
      {state.s === 'error' && state.error.kind === 'not-found' && (
        <div role="alert" className="notice notice-error">
          <h1>Story not found</h1>
          <p>There is no such story or snapshot on this machine.</p>
        </div>
      )}
      {state.s === 'error' && state.error.kind !== 'invalid' && state.error.kind !== 'not-found' && (
        <div role="alert" className="notice notice-error">
          <h1>Could not load the story</h1>
          <p>{describeError(state.error)}</p>
          <button type="button" onClick={onRetry}>
            Retry
          </button>
        </div>
      )}
    </main>
  );
}
