import { MAX_OPS, type EditOp } from './edit';
import type { StoryPayload } from './types';

/**
 * The draft/preview state machine. The displayed story is the base story while the draft is empty, and otherwise the
 * latest preview the server returned for the CURRENT op list. Every change to the op list bumps `version`; a response
 * is accepted only if it carries the current version, so a stale response can never be shown.
 */

export interface DraftEntry {
  op: EditOp;
  /** The readable line, built when the op was queued (titles can change later in the draft). */
  text: string;
}

export interface PreviewFailure {
  kind: 'refused' | 'network';
  message: string;
  violations: string[];
}

export interface PreviewState {
  draft: DraftEntry[];
  version: number;
  /** The last preview that was accepted; shown while the next one loads or after a refusal. */
  good: StoryPayload | null;
  loading: boolean;
  failure: PreviewFailure | null;
}

export type PreviewAction =
  | { type: 'add'; entry: DraftEntry }
  | { type: 'undo' }
  | { type: 'discard' }
  | { type: 'retry' }
  | { type: 'loaded'; version: number; story: StoryPayload }
  | { type: 'failed'; version: number; failure: PreviewFailure };

export const initialPreview: PreviewState = { draft: [], version: 0, good: null, loading: false, failure: null };

const withDraft = (s: PreviewState, draft: DraftEntry[]): PreviewState =>
  draft.length === 0
    ? { draft, version: s.version + 1, good: null, loading: false, failure: null }
    : { draft, version: s.version + 1, good: s.good, loading: true, failure: null };

export function previewReducer(s: PreviewState, a: PreviewAction): PreviewState {
  switch (a.type) {
    case 'add':
      return s.draft.length >= MAX_OPS ? s : withDraft(s, [...s.draft, a.entry]);
    case 'undo':
      return s.draft.length === 0 ? s : withDraft(s, s.draft.slice(0, -1));
    case 'discard':
      return s.draft.length === 0 ? s : withDraft(s, []);
    case 'retry':
      return s.draft.length === 0 ? s : { ...s, version: s.version + 1, loading: true, failure: null };
    case 'loaded':
      return a.version !== s.version || s.draft.length === 0 ? s : { ...s, good: a.story, loading: false, failure: null };
    case 'failed':
      return a.version !== s.version || s.draft.length === 0 ? s : { ...s, loading: false, failure: a.failure };
  }
}

export function displayedStory(base: StoryPayload, s: PreviewState): StoryPayload {
  return s.draft.length === 0 ? base : (s.good ?? base);
}

/** Apply needs a draft that the server has accepted: not loading, not refused. */
export function canApply(s: PreviewState): boolean {
  return s.draft.length > 0 && !s.loading && s.failure === null;
}
