import { describe, expect, it } from 'vitest';
import { expandable, extendText, revealFor, roomAround, spanOf, stepReveal } from './expand';
import { parseHunk } from './hunk';
import type { Unit } from './types';

const text = (os: number, ns: number) => `@@ -${os},4 +${ns},5 @@\n ctx a\n-old\n+new 1\n+new 2\n ctx b\n ctx c`;
const unit = (id: string, os: number, ns: number, over: Partial<Unit> = {}): Unit =>
  ({ id, unit: 'hunk', fileId: 'f', path: 'a.cs', oldPath: 'a.cs', newPath: 'a.cs', kind: 'modify', old: { start: os, count: 4 }, new: { start: ns, count: 5 }, added: 2, removed: 1, text: text(os, ns), ...over }) as Unit;

describe('spanOf', () => {
  it('reads both ranges from the text, ends exclusive', () => {
    expect(spanOf(text(10, 12))).toEqual({ oldStart: 10, newStart: 12, oldEnd: 14, newEnd: 17 });
    expect(spanOf('no header')).toBeNull();
  });
});

describe('roomAround', () => {
  const a = unit('a', 10, 10);
  const b = unit('b', 40, 42);
  it('the first hunk has room up to line 1; a later one up to the previous hunk', () => {
    expect(roomAround(a, [a, b], 100).before).toBe(9);
    expect(roomAround(b, [a, b], 100).before).toBe(42 - 15);
  });
  it('room below is up to the next hunk, or the end of the file', () => {
    expect(roomAround(a, [a, b], 100).after).toBe(42 - 15);
    expect(roomAround(b, [a, b], 100).after).toBe(101 - 47);
  });
  it('unknown file length means unlimited room below; touching hunks have none', () => {
    expect(roomAround(b, [a, b], null).after).toBe(Number.POSITIVE_INFINITY);
    const c = unit('c', 14, 15);
    expect(roomAround(a, [a, c], 100).after).toBe(0);
    expect(roomAround(c, [a, c], 100).before).toBe(0);
  });
  it('only hunks of the same file count', () => {
    const other = unit('o', 12, 12, { path: 'b.cs', newPath: 'b.cs' });
    expect(roomAround(a, [a, other], 100).after).toBe(101 - 15);
  });
  it('a hunk shown in two cards is the same hunk', () => {
    expect(roomAround(a, [a, a], 100).before).toBe(9);
  });
});

describe('extendText', () => {
  it('adds context above and below with the numbers right on both sides', () => {
    const t = extendText(text(10, 12), ['x11', 'x12'.replace('12', '11b')], ['y17', 'y18']);
    const lines = parseHunk(t);
    expect(lines[0]!.code).toBe('@@ -8,8 +10,9 @@');
    const ctx = lines.filter((l) => l.kind === 'ctx');
    expect(ctx[0]).toMatchObject({ oldNo: 8, newNo: 10 });
    expect(ctx[1]).toMatchObject({ oldNo: 9, newNo: 11 });
    const last = lines[lines.length - 1]!;
    expect(last).toMatchObject({ kind: 'ctx', oldNo: 15, newNo: 18 });
    // the changed lines keep their own numbers
    expect(lines.find((l) => l.kind === 'del')).toMatchObject({ oldNo: 11 });
    expect(lines.find((l) => l.kind === 'add')).toMatchObject({ newNo: 13 });
  });
  it('is the text itself when nothing is added', () => {
    expect(extendText(text(1, 1), [], [])).toBe(text(1, 1));
  });
});

describe('stepReveal and expandable', () => {
  it('steps by 20 and stops at the room', () => {
    expect(stepReveal(0, 100)).toBe(20);
    expect(stepReveal(90, 100)).toBe(100);
    expect(stepReveal(0, 5)).toBe(5);
  });
  it('added, deleted and non-hunk units have nothing to reveal', () => {
    expect(expandable(unit('a', 1, 1))).toBe(true);
    expect(expandable(unit('a', 1, 1, { kind: 'add', old: null }))).toBe(false);
    expect(expandable(unit('a', 1, 1, { kind: 'delete', new: null }))).toBe(false);
    expect(expandable(unit('a', 1, 1, { unit: 'file' }))).toBe(false);
  });
});

describe('revealFor', () => {
  const a = unit('a', 10, 10);
  const b = unit('b', 40, 42);
  it('lines above the first hunk are revealed upward from it', () => {
    expect(revealFor('head', 3, 4, [a, b])).toEqual({ unitId: 'a', dir: 'before', count: 7 });
  });
  it('lines between hunks are revealed downward from the hunk above', () => {
    expect(revealFor('head', 20, 22, [a, b])).toEqual({ unitId: 'a', dir: 'after', count: 8 });
  });
  it('lines after the last hunk', () => {
    expect(revealFor('head', 60, 60, [a, b])).toEqual({ unitId: 'b', dir: 'after', count: 60 - 47 + 1 });
  });
  it('the old side counts in old numbers', () => {
    expect(revealFor('base', 3, 3, [a, b])).toEqual({ unitId: 'a', dir: 'before', count: 7 });
    expect(revealFor('base', 20, 20, [a, b])).toEqual({ unitId: 'a', dir: 'after', count: 20 - 14 + 1 });
  });
  it('a file with no hunks to reveal from gives nothing', () => {
    expect(revealFor('head', 3, 3, [])).toBeNull();
  });
});
