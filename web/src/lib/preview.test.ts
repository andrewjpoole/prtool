import { describe, expect, it } from 'vitest';
import type { EditOp } from './edit';
import { canApply, displayedStory, initialPreview, previewReducer, type PreviewAction, type PreviewState } from './preview';
import type { StoryPayload } from './types';

const story = (title: string): StoryPayload =>
  ({ pr: { owner: 'o', repo: 'r', number: 1, title, body: null, commits: [] }, producer: { kind: 'k', model: 'm', promptVersion: 'p' }, fingerprint: 'f', units: [], groups: [], changes: [], reviewed: [], stale: false });
const op = (id: string): EditOp => ({ op: 'deleteGroup', id });
const entry = (id: string) => ({ op: op(id), text: `delete ${id}` });
const run = (actions: PreviewAction[], from: PreviewState = initialPreview) => actions.reduce(previewReducer, from);
const base = story('base');

describe('draft and preview', () => {
  it('shows the base while the draft is empty and loads after the first op', () => {
    expect(displayedStory(base, initialPreview)).toBe(base);
    const s = run([{ type: 'add', entry: entry('a') }]);
    expect(s.loading).toBe(true);
    expect(s.version).toBe(1);
    expect(displayedStory(base, s)).toBe(base);
    expect(canApply(s)).toBe(false);
  });

  it('accepts a response for the current version only', () => {
    let s = run([{ type: 'add', entry: entry('a') }, { type: 'add', entry: entry('b') }]);
    expect(s.version).toBe(2);
    const stale = story('stale');
    s = previewReducer(s, { type: 'loaded', version: 1, story: stale });
    expect(s.good).toBeNull();
    expect(s.loading).toBe(true);
    const fresh = story('fresh');
    s = previewReducer(s, { type: 'loaded', version: 2, story: fresh });
    expect(displayedStory(base, s)).toBe(fresh);
    expect(canApply(s)).toBe(true);
    // a late stale answer after the good one changes nothing
    expect(previewReducer(s, { type: 'loaded', version: 1, story: stale })).toBe(s);
    expect(previewReducer(s, { type: 'failed', version: 1, failure: { kind: 'refused', message: 'x', violations: [] } })).toBe(s);
  });

  it('keeps the last good preview while the next loads', () => {
    const good = story('good');
    let s = run([{ type: 'add', entry: entry('a') }]);
    s = previewReducer(s, { type: 'loaded', version: 1, story: good });
    s = previewReducer(s, { type: 'add', entry: entry('b') });
    expect(s.loading).toBe(true);
    expect(displayedStory(base, s)).toBe(good);
  });

  it('a refusal keeps the last good display and disables apply until the op is undone', () => {
    const good = story('good');
    let s = run([{ type: 'add', entry: entry('a') }]);
    s = previewReducer(s, { type: 'loaded', version: 1, story: good });
    s = previewReducer(s, { type: 'add', entry: entry('bad') });
    s = previewReducer(s, { type: 'failed', version: 2, failure: { kind: 'refused', message: 'no', violations: ['v'] } });
    expect(s.failure?.message).toBe('no');
    expect(canApply(s)).toBe(false);
    expect(displayedStory(base, s)).toBe(good);
    expect(s.draft).toHaveLength(2);
    // undo restarts the preview of the remaining ops and clears the failure
    s = previewReducer(s, { type: 'undo' });
    expect(s.failure).toBeNull();
    expect(s.loading).toBe(true);
    expect(s.draft.map((d) => d.text)).toEqual(['delete a']);
    s = previewReducer(s, { type: 'loaded', version: s.version, story: good });
    expect(canApply(s)).toBe(true);
  });

  it('undo to empty and discard return to the base', () => {
    let s = run([{ type: 'add', entry: entry('a') }]);
    s = previewReducer(s, { type: 'loaded', version: 1, story: story('p') });
    const undone = previewReducer(s, { type: 'undo' });
    expect(undone.draft).toEqual([]);
    expect(displayedStory(base, undone)).toBe(base);
    expect(undone.loading).toBe(false);
    s = run([{ type: 'add', entry: entry('b') }, { type: 'discard' }], s);
    expect(displayedStory(base, s)).toBe(base);
    expect(s.good).toBeNull();
    // a response that arrives after discard is dropped
    expect(previewReducer(s, { type: 'loaded', version: 3, story: story('late') }).good).toBeNull();
  });

  it('a network failure can be retried', () => {
    let s = run([{ type: 'add', entry: entry('a') }]);
    s = previewReducer(s, { type: 'failed', version: 1, failure: { kind: 'network', message: 'offline', violations: [] } });
    expect(canApply(s)).toBe(false);
    s = previewReducer(s, { type: 'retry' });
    expect(s.loading).toBe(true);
    expect(s.failure).toBeNull();
    expect(s.version).toBe(2);
    s = previewReducer(s, { type: 'loaded', version: 2, story: story('ok') });
    expect(canApply(s)).toBe(true);
  });

  it('ignores undo, discard and retry on an empty draft, and caps the draft', () => {
    expect(previewReducer(initialPreview, { type: 'undo' })).toBe(initialPreview);
    expect(previewReducer(initialPreview, { type: 'discard' })).toBe(initialPreview);
    expect(previewReducer(initialPreview, { type: 'retry' })).toBe(initialPreview);
    let s = initialPreview;
    for (let i = 0; i < 510; i++) s = previewReducer(s, { type: 'add', entry: entry('a') });
    expect(s.draft).toHaveLength(500);
  });
});
