import { describe, expect, it } from 'vitest';
import { agoText, extendRange, indexThreads, mayRefresh, nextDelay, outdatedFor, parseComments, splitSuggestions, spanOfThread, suggestionBlock, threadsAt, type Thread } from './comments';

const c = (id: string, extra: Record<string, unknown> = {}) => ({ id, databaseId: 1, author: 'me', body: 'hi', createdAt: '', updatedAt: '', canUpdate: true, canDelete: true, pending: false, reactions: [], ...extra });
const t = (id: string, over: Record<string, unknown> = {}) => ({ id, resolved: false, outdated: false, path: 'src/a.cs', side: 'RIGHT', line: 3, startLine: null, startSide: null, originalLine: 3, canResolve: true, canUnresolve: false, comments: [c('c1')], ...over });
const doc = (threads: unknown[]) => parseComments({ viewer: { login: 'me' }, fetchedAt: '2026-12-09T12:00:00Z', threads, conversation: [c('x')], pendingReview: null })!;

describe('parseComments', () => {
  it('reads the document and drops what is malformed', () => {
    const d = doc([t('a'), { id: 'bad' }, t('empty', { comments: [] }), t('b', { side: 'MIDDLE' })]);
    expect(d.threads.map((x) => x.id)).toEqual(['a']);
    expect(d.viewer).toBe('me');
    expect(d.conversation).toHaveLength(1);
    expect(parseComments('nope')).toBeNull();
  });
});

describe('anchoring threads to lines', () => {
  const d = doc([t('a'), t('b', { side: 'LEFT', line: 7 }), t('o', { outdated: true, line: null, originalLine: 9 }), t('r', { startLine: 2, line: 4, resolved: true })]);
  const idx = indexThreads(d.threads);
  it('finds a thread by path, side and line', () => {
    expect(threadsAt(idx, ['src/a.cs'], 'RIGHT', 3).map((x) => x.id)).toEqual(['a']);
    expect(threadsAt(idx, ['src/a.cs'], 'LEFT', 7).map((x) => x.id)).toEqual(['b']);
    expect(threadsAt(idx, ['src/a.cs'], 'RIGHT', 7)).toEqual([]);
    expect(threadsAt(idx, ['src/a.cs'], 'RIGHT', null)).toEqual([]);
  });
  it('a range thread sits at its last line', () => {
    expect(threadsAt(idx, ['src/a.cs'], 'RIGHT', 4).map((x) => x.id)).toEqual(['r']);
    expect(spanOfThread(d.threads.find((x) => x.id === 'r') as Thread)).toEqual({ from: 2, to: 4 });
  });
  it('tries the old and the new name of a renamed file, once each', () => {
    expect(threadsAt(idx, ['old/a.cs', 'src/a.cs', 'src/a.cs'], 'RIGHT', 3)).toHaveLength(1);
  });
  it('outdated threads are in their own group per file, not at a line', () => {
    expect(outdatedFor(idx, ['src/a.cs']).map((x) => x.id)).toEqual(['o']);
    expect(outdatedFor(idx, ['other.cs'])).toEqual([]);
    expect(spanOfThread(d.threads.find((x) => x.id === 'o') as Thread)).toBeNull();
  });
});

describe('extendRange', () => {
  it('a plain click is one line; shift-click or drag extends on the same side in either direction', () => {
    expect(extendRange(null, { side: 'RIGHT', n: 5 }, false)).toEqual({ side: 'RIGHT', from: 5, to: 5 });
    expect(extendRange({ side: 'RIGHT', n: 5 }, { side: 'RIGHT', n: 9 }, true)).toEqual({ side: 'RIGHT', from: 5, to: 9 });
    expect(extendRange({ side: 'RIGHT', n: 9 }, { side: 'RIGHT', n: 5 }, true)).toEqual({ side: 'RIGHT', from: 5, to: 9 });
  });
  it('another side starts afresh', () => {
    expect(extendRange({ side: 'LEFT', n: 5 }, { side: 'RIGHT', n: 9 }, true)).toEqual({ side: 'RIGHT', from: 9, to: 9 });
  });
});

describe('suggestions', () => {
  it('splits text and suggestion blocks, leaving other fences alone', () => {
    const body = 'Please:\n```suggestion\nfoo();\nbar();\n```\nand\n```js\nx\n```';
    expect(splitSuggestions(body)).toEqual([
      { kind: 'text', text: 'Please:' },
      { kind: 'suggestion', lines: ['foo();', 'bar();'] },
      { kind: 'text', text: 'and\n```js\nx\n```' },
    ]);
  });
  it('an unclosed suggestion fence stays text; an empty one deletes the lines', () => {
    expect(splitSuggestions('```suggestion\nx')).toEqual([{ kind: 'text', text: '```suggestion\nx' }]);
    expect(splitSuggestions('```suggestion\n```')).toEqual([{ kind: 'suggestion', lines: [] }]);
  });
  it('the inserted block holds the selected lines', () => {
    expect(suggestionBlock(['a', 'b'])).toBe('```suggestion\na\nb\n```');
  });
});

describe('refresh rules', () => {
  it('a minute normally; doubling per failure up to 15 minutes; longer while throttled', () => {
    expect(nextDelay({ failures: 0, throttled: false })).toBe(60_000);
    expect(nextDelay({ failures: 2, throttled: false })).toBe(240_000);
    expect(nextDelay({ failures: 9, throttled: false })).toBe(15 * 60_000);
    expect(nextDelay({ failures: 0, throttled: true })).toBe(120_000);
  });
  it('waits while hidden, while text is being edited, or while a write is in flight', () => {
    expect(mayRefresh({ hidden: false, dirty: 0, busy: false })).toBe(true);
    expect(mayRefresh({ hidden: true, dirty: 0, busy: false })).toBe(false);
    expect(mayRefresh({ hidden: false, dirty: 1, busy: false })).toBe(false);
    expect(mayRefresh({ hidden: false, dirty: 0, busy: true })).toBe(false);
  });
  it('says how old the data is', () => {
    const at = '2026-12-09T12:00:00Z';
    const base = Date.parse(at);
    expect(agoText(at, base + 2000)).toBe('updated just now');
    expect(agoText(at, base + 30_000)).toBe('updated 30s ago');
    expect(agoText(at, base + 5 * 60_000)).toBe('updated 5m ago');
    expect(agoText(null, base)).toBe('not loaded yet');
  });
});

import { inDiff } from './commentsDiff';
import type { Unit } from './types';

describe('inDiff', () => {
  const u = { id: 'h', unit: 'hunk', path: 'a.cs', oldPath: 'a.cs', newPath: 'a.cs', text: '@@ -10,2 +10,3 @@\n x\n-y\n+z\n+w' } as unknown as Unit;
  it('only lines inside a hunk can be commented, per side', () => {
    expect(inDiff([u], 'a.cs', 'RIGHT', 10)).toBe(true);
    expect(inDiff([u], 'a.cs', 'RIGHT', 12)).toBe(true);
    expect(inDiff([u], 'a.cs', 'RIGHT', 13)).toBe(false);
    expect(inDiff([u], 'a.cs', 'LEFT', 11)).toBe(true);
    expect(inDiff([u], 'a.cs', 'LEFT', 12)).toBe(false);
    expect(inDiff([u], 'b.cs', 'RIGHT', 10)).toBe(false);
  });
});
