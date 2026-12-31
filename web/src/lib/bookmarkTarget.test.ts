import { describe, expect, it } from 'vitest';
import { jumpedText, resolveBookmark } from './bookmarkTarget';
import type { Unit } from './types';

const body = (o: { start: number; count: number } | null, n: { start: number; count: number } | null): string => {
  const oc = o?.count ?? 0;
  const nc = n?.count ?? 0;
  const c = Math.min(oc, nc);
  return [`@@ -${o?.start ?? 0},${oc} +${n?.start ?? 0},${nc} @@`, ...Array(c).fill(' x'), ...Array(oc - c).fill('-x'), ...Array(nc - c).fill('+x')].join('\n');
};
const hunk = (id: string, path: string, over: Partial<Unit> = {}): Unit => {
  const u = { id, unit: 'hunk', fileId: `f:${path}`, path, oldPath: path, newPath: path, kind: 'modify', old: { start: 10, count: 6 }, new: { start: 10, count: 8 }, added: 3, removed: 1, text: '', ...over } as Unit;
  return { ...u, text: body(u.old, u.new) };
};
const units: Unit[] = [
  hunk('h1', 'src/a.cs'),
  hunk('h2', 'src/a.cs', { old: { start: 40, count: 3 }, new: { start: 42, count: 5 } }),
  hunk('h3', 'docs/g.md', { old: null, new: { start: 1, count: 4 }, oldPath: null, kind: 'add' }),
  hunk('h4', 'old/gone.md', { old: { start: 1, count: 3 }, new: null, newPath: null, kind: 'delete' }),
  { ...hunk('f1', 'bin/logo.png'), unit: 'file', old: null, new: null },
  { ...hunk('r1', 'lib/new.cs'), unit: 'file', kind: 'rename', oldPath: 'src/old.cs', newPath: 'lib/new.cs', old: null, new: null },
];
const pr = { owner: 'Example-Org', repo: 'example-repo' };
const b = (over: Record<string, unknown> = {}) => ({ path: 'src/a.cs', side: 'head' as const, repo: null as string | null, from: 12, to: 14, ...over });

describe('resolveBookmark', () => {
  it('lines inside a hunk resolve to that hunk', () => {
    expect(resolveBookmark(b(), units, pr)).toEqual({ kind: 'hunk', unitId: 'h1', side: 'head', from: 12, to: 14 });
    expect(resolveBookmark(b({ from: 44, to: 44 }), units, pr)).toMatchObject({ kind: 'hunk', unitId: 'h2' });
  });
  it('the range is cut at the end of the hunk', () => {
    expect(resolveBookmark(b({ from: 15, to: 30 }), units, pr)).toEqual({ kind: 'hunk', unitId: 'h1', side: 'head', from: 15, to: 17 });
  });
  it('the other side uses the old line numbers', () => {
    expect(resolveBookmark(b({ side: 'base', from: 11, to: 11 }), units, pr)).toMatchObject({ kind: 'hunk', unitId: 'h1', side: 'base' });
    // new line 17 is in h1 on the head side but past its old range (10-15)
    expect(resolveBookmark(b({ side: 'base', from: 17, to: 17 }), units, pr)).toMatchObject({ kind: 'reveal', unitId: 'h1', dir: 'after', side: 'base' });
    expect(resolveBookmark(b({ side: 'base', path: 'old/gone.md', from: 2, to: 2 }), units, pr)).toMatchObject({ kind: 'hunk', unitId: 'h4' });
  });
  it('a modified file, lines outside every hunk: revealed as context next to the nearest hunk', () => {
    expect(resolveBookmark(b({ from: 1, to: 3 }), units, pr)).toEqual({ kind: 'reveal', unitId: 'h1', dir: 'before', count: 9, side: 'head', from: 1, to: 3 });
    expect(resolveBookmark(b({ from: 30, to: 31 }), units, pr)).toMatchObject({ kind: 'reveal', unitId: 'h1', dir: 'after' });
    expect(resolveBookmark(b({ from: 50, to: 51 }), units, pr)).toMatchObject({ kind: 'reveal', unitId: 'h2', dir: 'after', count: 51 - 47 + 1 });
  });
  it('an added file and a deleted file (head side of a deleted file has nothing)', () => {
    expect(resolveBookmark(b({ path: 'docs/g.md', from: 2, to: 3 }), units, pr)).toMatchObject({ kind: 'hunk', unitId: 'h3' });
    expect(resolveBookmark(b({ path: 'old/gone.md', from: 1, to: 1 }), units, pr)).toEqual({ kind: 'page' });
  });
  it('a file the PR touches without lines (binary, rename) is shown whole in its card, as before', () => {
    expect(resolveBookmark(b({ path: 'bin/logo.png' }), units, pr)).toEqual({ kind: 'whole', unitId: 'f1' });
    expect(resolveBookmark(b({ path: 'lib/new.cs' }), units, pr)).toEqual({ kind: 'whole', unitId: 'r1' });
  });
  it('an untouched file goes to the file page', () => {
    expect(resolveBookmark(b({ path: 'src/Widgets/Widget.cs' }), units, pr)).toEqual({ kind: 'page' });
  });
  it('another repository goes to the file page, even for a path the PR changed; the PR repo (any case) does not', () => {
    expect(resolveBookmark(b({ repo: 'example-org/shared-kit' }), units, pr)).toEqual({ kind: 'page' });
    expect(resolveBookmark(b({ repo: 'example-org/example-repo' }), units, pr)).toMatchObject({ kind: 'hunk' });
  });
  it('announcement text', () => {
    expect(jumpedText('src/a.cs', 3, 3)).toBe('Jumped to src/a.cs:3');
    expect(jumpedText('src/a.cs', 3, 8)).toBe('Jumped to src/a.cs:3-8');
  });
});
