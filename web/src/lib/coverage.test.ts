import { describe, expect, it } from 'vitest';
import { applyOp, fileKey, type CodeFile, type Span } from './ranges';
import { changedOf, clearOps, coveredUnits, isCovered, shownLines, unitFiles } from './coverage';
import type { Unit } from './types';

const text = ['@@ -10,5 +10,6 @@', ' ctx a', '-old b', '-old c', '+new b', '+new c', '+new d', ' ctx e'].join('\n');

const unit = (over: Partial<Unit> = {}): Unit => ({
  id: 'u1',
  unit: 'hunk',
  fileId: 'f',
  path: 'a.ts',
  oldPath: 'a.ts',
  newPath: 'a.ts',
  kind: 'modify',
  old: { start: 10, count: 5 },
  new: { start: 10, count: 6 },
  added: 3,
  removed: 2,
  text,
  ...over,
});

/** Marked ranges as the viewer holds them, applied through the same pure ops. */
function marks(ops: [CodeFile['side'], 'mark' | 'unmark', number, number][], u = unit()) {
  const f = unitFiles(u);
  const m = new Map<string, readonly Span[]>();
  for (const [side, op, a, b] of ops) {
    const file = side === 'head' ? f.head : f.base;
    m.set(fileKey(file), applyOp(m.get(fileKey(file)) ?? [], op, a, b));
  }
  return (file: CodeFile) => m.get(fileKey(file)) ?? [];
}

const covered = (ops: Parameters<typeof marks>[0], u = unit()) => coveredUnits([u], changedOf([u]), marks(ops, u)).has(u.id);

describe('shownLines', () => {
  it('numbers added lines on the new side, removed on the old side, context on both', () => {
    expect(shownLines(text)).toEqual([
      { kind: 'ctx', oldNo: 10, newNo: 10 },
      { kind: 'del', oldNo: 11, newNo: null },
      { kind: 'del', oldNo: 12, newNo: null },
      { kind: 'add', oldNo: null, newNo: 11 },
      { kind: 'add', oldNo: null, newNo: 12 },
      { kind: 'add', oldNo: null, newNo: 13 },
      { kind: 'ctx', oldNo: 13, newNo: 14 },
    ]);
  });
});

describe('derived reviewed from marked ranges', () => {
  it('is not reviewed with nothing marked or with a gap', () => {
    expect(covered([])).toBe(false);
    expect(covered([['head', 'mark', 11, 12], ['base', 'mark', 11, 12]])).toBe(false); // head line 13 missing
    expect(covered([['head', 'mark', 11, 13], ['base', 'mark', 11, 11]])).toBe(false); // base line 12 missing
  });
  it('needs both sides when the hunk both adds and removes', () => {
    expect(covered([['head', 'mark', 11, 13]])).toBe(false);
    expect(covered([['head', 'mark', 11, 13], ['base', 'mark', 11, 12]])).toBe(true);
  });
  it('several ranges together cover it: adjacent and overlapping ones merge', () => {
    expect(covered([['head', 'mark', 11, 11], ['head', 'mark', 12, 12], ['head', 'mark', 13, 13], ['base', 'mark', 11, 11], ['base', 'mark', 11, 12]])).toBe(true);
    expect(covered([['head', 'mark', 10, 12], ['head', 'mark', 12, 20], ['base', 'mark', 1, 100]])).toBe(true);
  });
  it('a range can be larger than the hunk and context lines are not needed', () => {
    expect(covered([['head', 'mark', 11, 13], ['base', 'mark', 11, 12]])).toBe(true); // ctx at 10 and 14 unmarked
  });
  it('one range over the visible new-side lines of the hunk covers the removed lines it runs across', () => {
    expect(covered([['head', 'mark', 10, 14]])).toBe(true); // first to last visible line
    expect(covered([['head', 'mark', 11, 13]])).toBe(false); // the removed lines sit below context 10, which is not covered
    expect(covered([['head', 'mark', 12, 13]])).toBe(false); // added line 11 is not covered
  });
  it('a range on the old side runs across added lines the same way', () => {
    const t = ['@@ -1,3 +1,4 @@', ' a', '+x', '+y', ' b', ' c'].join('\n');
    const u = unit({ text: t });
    expect(covered([['base', 'mark', 1, 3]], u)).toBe(true);
    expect(covered([['base', 'mark', 2, 3]], u)).toBe(false); // the line above the added run is not covered
  });
  it('a removed line between covered and uncovered neighbours is not covered', () => {
    const t = ['@@ -1,4 +1,3 @@', ' a', '-x', ' b', ' c'].join('\n');
    const u = unit({ text: t });
    expect(covered([['head', 'mark', 1, 3]], u)).toBe(true);
    expect(covered([['head', 'mark', 1, 1]], u)).toBe(false); // b (new 2) not covered
    expect(covered([['head', 'mark', 2, 3]], u)).toBe(false); // a (new 1) not covered
    expect(covered([['base', 'mark', 2, 2]], u)).toBe(true);
  });
  it('removing a range un-derives it', () => {
    expect(covered([['head', 'mark', 11, 13], ['base', 'mark', 11, 12], ['head', 'unmark', 12, 12]])).toBe(false);
  });
  it('a pure addition needs only the head side; a pure deletion only the base side', () => {
    const add = unit({ text: '@@ -0,0 +1,2 @@\n+a\n+b' });
    expect(covered([['head', 'mark', 1, 2]], add)).toBe(true);
    const del = unit({ text: '@@ -4,2 +3,0 @@\n-a\n-b' });
    expect(covered([['base', 'mark', 4, 5]], del)).toBe(true);
    expect(covered([['head', 'mark', 1, 9]], del)).toBe(false);
  });
  it('a rename marks the old path on the base side and the new path on the head side', () => {
    const u = unit({ kind: 'rename', oldPath: 'old.ts', newPath: 'new.ts', path: 'new.ts' });
    expect(unitFiles(u).head.path).toBe('new.ts');
    expect(unitFiles(u).base.path).toBe('old.ts');
    expect(covered([['head', 'mark', 11, 13], ['base', 'mark', 11, 12]], u)).toBe(true);
  });
  it('ranges of another file do not count, and a hunk with no changed lines is never covered', () => {
    const other = unit({ id: 'u2', path: 'b.ts', oldPath: 'b.ts', newPath: 'b.ts' });
    const spansOf = marks([['head', 'mark', 1, 100], ['base', 'mark', 1, 100]], other);
    expect(coveredUnits([unit()], changedOf([unit()]), spansOf).size).toBe(0);
    expect(isCovered([{ kind: 'ctx', oldNo: 1, newNo: 1 }], [[1, 9]], [[1, 9]])).toBe(false);
  });
  it('a file is reviewed when each of its hunks is', () => {
    const a = unit({ id: 'a' });
    const b = unit({ id: 'b', text: '@@ -50,2 +50,2 @@\n c\n-x\n+y' });
    const spansOf = marks([['head', 'mark', 11, 13], ['base', 'mark', 11, 12], ['head', 'mark', 51, 51]]);
    expect([...coveredUnits([a, b], changedOf([a, b]), spansOf)]).toEqual(['a']);
    const all = marks([['head', 'mark', 11, 13], ['base', 'mark', 11, 12], ['head', 'mark', 51, 51], ['base', 'mark', 51, 51]]);
    expect([...coveredUnits([a, b], changedOf([a, b]), all)].sort()).toEqual(['a', 'b']);
  });
});

describe('clearOps', () => {
  it('unmarks from the first to the last numbered line of each side, and clearing un-derives the hunk', () => {
    const ch = shownLines(text);
    expect(clearOps(ch)).toEqual([
      { side: 'head', from: 10, to: 14 },
      { side: 'base', from: 10, to: 13 },
    ]);
    const ops: Parameters<typeof marks>[0] = [['head', 'mark', 1, 99], ['base', 'mark', 1, 99]];
    expect(covered(ops)).toBe(true);
    for (const o of clearOps(ch)) ops.push([o.side, 'unmark', o.from, o.to]);
    expect(covered(ops)).toBe(false);
  });
});
