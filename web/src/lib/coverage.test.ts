import { describe, expect, it } from 'vitest';
import { applyOp, fileKey, type CodeFile, type Span } from './ranges';
import { changedOf, changedSpans, clearOps, coveredUnits, isCovered, unitFiles } from './coverage';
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

describe('changedSpans', () => {
  it('lists added lines on the head side and removed lines on the base side, never context', () => {
    expect(changedSpans(text)).toEqual({ head: [[11, 13]], base: [[11, 12]] });
  });
  it('merges adjacent lines and keeps gaps', () => {
    const t = ['@@ -1,4 +1,4 @@', '+a', ' x', '+b', '-c'].join('\n');
    expect(changedSpans(t)).toEqual({ head: [[1, 1], [3, 3]], base: [[2, 2]] });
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
    expect(isCovered({ head: [], base: [] }, [[1, 9]], [[1, 9]])).toBe(false);
  });
  it('a file is reviewed when each of its hunks is', () => {
    const a = unit({ id: 'a' });
    const b = unit({ id: 'b', text: '@@ -50,1 +50,1 @@\n-x\n+y' });
    const spansOf = marks([['head', 'mark', 11, 13], ['base', 'mark', 11, 12], ['head', 'mark', 50, 50]]);
    expect([...coveredUnits([a, b], changedOf([a, b]), spansOf)]).toEqual(['a']);
    const all = marks([['head', 'mark', 11, 13], ['base', 'mark', 11, 12], ['head', 'mark', 50, 50], ['base', 'mark', 50, 50]]);
    expect([...coveredUnits([a, b], changedOf([a, b]), all)].sort()).toEqual(['a', 'b']);
  });
});

describe('clearOps', () => {
  it('unmarks from the first to the last changed line of each side, and clearing un-derives the hunk', () => {
    const ch = changedSpans(text);
    expect(clearOps(ch)).toEqual([
      { side: 'head', from: 11, to: 13 },
      { side: 'base', from: 11, to: 12 },
    ]);
    const ops: Parameters<typeof marks>[0] = [['head', 'mark', 1, 99], ['base', 'mark', 1, 99]];
    expect(covered(ops)).toBe(true);
    for (const o of clearOps(ch)) ops.push([o.side, 'unmark', o.from, o.to]);
    expect(covered(ops)).toBe(false);
  });
});
