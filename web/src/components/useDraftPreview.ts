import { useCallback, useEffect, useReducer } from 'react';
import { describeError, postEditPreview } from '../lib/api';
import { canApply, displayedStory, initialPreview, previewReducer, type DraftEntry } from '../lib/preview';
import type { StoryPayload, StoryRef } from '../lib/types';

const DEBOUNCE_MS = 150;

/** The draft, and the server's preview of it. Requests are debounced and aborted when the op list changes. */
export function useDraftPreview(base: StoryPayload, storyRef: StoryRef) {
  const [state, dispatch] = useReducer(previewReducer, initialPreview);
  const { version, draft } = state;
  const opsKey = draft.length;

  useEffect(() => {
    if (opsKey === 0) return;
    const controller = new AbortController();
    const ops = draft.map((d) => d.op);
    const timer = setTimeout(() => {
      void postEditPreview(storyRef, ops, controller.signal).then((r) => {
        if (controller.signal.aborted) return;
        if (r.ok) dispatch({ type: 'loaded', version, story: r.data });
        else if (r.error.kind === 'refused') dispatch({ type: 'failed', version, failure: { kind: 'refused', message: r.error.message, violations: r.error.violations } });
        else dispatch({ type: 'failed', version, failure: { kind: 'network', message: describeError(r.error), violations: [] } });
      });
    }, DEBOUNCE_MS);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
    // The version changes with every change to the op list (including retry).
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [version]);

  return {
    state,
    draft,
    displayed: displayedStory(base, state),
    canApply: canApply(state),
    add: useCallback((entry: DraftEntry) => dispatch({ type: 'add', entry }), []),
    undo: useCallback(() => dispatch({ type: 'undo' }), []),
    discard: useCallback(() => dispatch({ type: 'discard' }), []),
    retry: useCallback(() => dispatch({ type: 'retry' }), []),
  };
}
