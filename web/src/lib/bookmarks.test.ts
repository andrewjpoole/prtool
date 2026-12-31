import { describe, expect, it } from 'vitest';
import { addBody, bookmarkOf, defaultLabel, findExact, hrefOf, storyLinkOf, indexBookmarks, linesLabel, noteSnippet, parseAll, parseBookmark, parseBookmarks, startingAt, withAdded, withPatched, withReplaced, withoutId, type Bookmark } from './bookmarks';

const ref = { owner: 'o', repo: 'r', number: 7, file: 'story.json' };
const wire = (over: Record<string, unknown> = {}) => ({ id: 'b1', path: 'src/a.cs', side: 'head', repo: null, sha: null, from: 4, to: 9, label: 'l', createdAt: 't', ...over });
const bm = (over: Partial<Bookmark> = {}): Bookmark => ({ id: 'b1', path: 'src/a.cs', side: 'head', repo: null, sha: null, from: 4, to: 9, label: 'l', createdAt: 't', ...over });
const file = { path: 'src/a.cs', side: 'head', repo: null, sha: null };

describe('labels and text', () => {
  it('default label is path:from-to, or path:n', () => {
    expect(defaultLabel('src/a.cs', 4, 9)).toBe('src/a.cs:4-9');
    expect(defaultLabel('src/a.cs', 4, 4)).toBe('src/a.cs:4');
    expect(defaultLabel('x'.repeat(500), 1, 2).length).toBe(200);
    expect(linesLabel(3, 3)).toBe('line 3');
    expect(linesLabel(3, 8)).toBe('lines 3-8');
  });
  it('note snippets use the first non-empty line, cut', () => {
    expect(noteSnippet(undefined)).toBe('');
    expect(noteSnippet('\n\n first line \nsecond')).toBe('first line');
    expect(noteSnippet('a'.repeat(200), 10)).toBe('aaaaaaaaa…');
  });
});

describe('reading the server', () => {
  it('reads a bookmark, with the optional parts', () => {
    expect(parseBookmark(wire())).toEqual(bm());
    expect(parseBookmark(wire({ note: 'n', story: 's.json', repo: 'o/x', sha: 'abc', side: 'base' }))).toMatchObject({ note: 'n', story: 's.json', repo: 'o/x', sha: 'abc', side: 'base' });
  });
  it('refuses what is malformed', () => {
    for (const bad of [null, 'x', {}, wire({ id: '' }), wire({ path: '' }), wire({ side: 'left' }), wire({ from: 0 }), wire({ from: 1.5 }), wire({ from: 9, to: 4 }), wire({ to: '9' }), wire({ label: 5 }), wire({ repo: 'o/x' }), wire({ sha: 'abc' })]) expect(parseBookmark(bad)).toBeNull();
    expect(parseBookmarks([wire(), 'junk', wire({ id: '' })])).toHaveLength(1);
    expect(parseBookmarks(undefined)).toEqual([]);
  });
  it('reads the cross-PR list defensively', () => {
    const all = parseAll({ prs: [{ id: 'o/r#1', owner: 'o', repo: 'r', number: 1, title: 'T', bookmarks: [wire(), 'junk'] }, { owner: 'o', repo: 'r', number: 2, bookmarks: [] }, 'x', { owner: 1 }] });
    expect(all).toHaveLength(1);
    expect(all[0]).toMatchObject({ id: 'o/r#1', title: 'T' });
    expect(parseAll(null)).toEqual([]);
  });
});

describe('matching lines', () => {
  const list = [bm(), bm({ id: 'b2', from: 4, to: 4 }), bm({ id: 'b3', side: 'base' }), bm({ id: 'b4', path: 'z.cs' }), bm({ id: 'b5', repo: 'o/x', sha: 'abc' })];
  it('finds exactly these lines of exactly this file', () => {
    expect(findExact(list, file, 4, 9)?.id).toBe('b1');
    expect(findExact(list, file, 4, 4)?.id).toBe('b2');
    expect(findExact(list, file, 4, 8)).toBeUndefined();
    expect(findExact(list, { ...file, side: 'base' }, 4, 9)?.id).toBe('b3');
    expect(findExact(list, { ...file, repo: 'o/x', sha: 'abc' }, 4, 9)?.id).toBe('b5');
    expect(findExact(list, { ...file, repo: 'o/x', sha: 'zzz' }, 4, 9)).toBeUndefined();
  });
  it('the gutter shows a bookmark on its first line only, per file and side', () => {
    expect(startingAt(list, file, 4).map((b) => b.id)).toEqual(['b1', 'b2']);
    expect(startingAt(list, file, 5)).toEqual([]);
    const at = indexBookmarks(list);
    expect(at(file, 4)?.map((b) => b.id)).toEqual(['b1', 'b2']);
    expect(at(file, 5)).toBeUndefined();
    expect(at({ ...file, side: 'base' }, 4)?.map((b) => b.id)).toEqual(['b3']);
    expect(at({ path: 'z.cs', side: 'head', repo: null, sha: null }, 4)?.map((b) => b.id)).toEqual(['b4']);
    expect(at({ ...file, repo: 'o/x', sha: 'abc' }, 4)?.map((b) => b.id)).toEqual(['b5']);
  });
});

describe('where a bookmark goes', () => {
  it('the file view at the lines, side, repo and sha, under the story it was made in', () => {
    expect(hrefOf(bm(), ref)).toBe('/f/o/r/7/story.json?path=src%2Fa.cs&side=head&lines=4-9');
    expect(hrefOf(bm({ from: 4, to: 4, side: 'base' }), ref)).toBe('/f/o/r/7/story.json?path=src%2Fa.cs&side=base&lines=4');
    expect(hrefOf(bm({ repo: 'o/x', sha: 'abc' }), ref)).toBe('/f/o/r/7/story.json?path=src%2Fa.cs&side=head&lines=4-9&repo=o%2Fx&sha=abc');
    expect(hrefOf(bm({ story: 'rabbit-holes.json' }), ref)).toContain('/f/o/r/7/rabbit-holes.json?');
  });
});

describe('optimistic list steps and requests', () => {
  const a = bm({ id: 'a' });
  const c = bm({ id: 'c', note: 'n' });
  it('add, replace, remove, patch', () => {
    expect(withAdded([a], c)).toEqual([a, c]);
    expect(withReplaced([a, c], 'c', { ...c, id: 'real' }).map((x) => x.id)).toEqual(['a', 'real']);
    expect(withoutId([a, c], 'a')).toEqual([c]);
    expect(withPatched([a, c], 'c', { label: 'new' })[1]).toMatchObject({ label: 'new', note: 'n' });
    expect(withPatched([a, c], 'c', { note: '' })[1]).not.toHaveProperty('note');
    expect(withPatched([a, c], 'zzz', { label: 'q' })).toEqual([a, c]);
  });
  it('builds the add request and reads the answer', () => {
    expect(addBody({ path: 'a', side: 'head', repo: null, sha: null }, 3, 5, 'L', 'story.json')).toEqual({ op: 'add', bookmark: { path: 'a', side: 'head', repo: null, sha: null, from: 3, to: 5, label: 'L', story: 'story.json' } });
    expect(bookmarkOf({ bookmark: wire(), total: 1 })?.id).toBe('b1');
    expect(bookmarkOf({})).toBeNull();
  });

  it('storyLinkOf points at the story page with the bookmark id', () => {
    const b = { id: 'b 1', path: 'a.cs', side: 'head' as const, repo: null, sha: null, from: 1, to: 1, label: 'x', story: 'other.json', createdAt: '' };
    expect(storyLinkOf(b, { owner: 'o', repo: 'r', number: 3, file: 'story.json' })).toBe('/s/o/r/3/other.json?bm=b%201');
    expect(storyLinkOf({ ...b, story: undefined }, { owner: 'o', repo: 'r', number: 3, file: 'story.json' })).toBe('/s/o/r/3/story.json?bm=b%201');
  });
});
