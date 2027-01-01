import { parseHunk } from './hunk';
import { covers, type CodeFile, type Span } from './ranges';
import type { Unit } from './types';

/* A hunk counts as reviewed by lines when every line it changes is covered by marked line ranges.
   Context lines are not required (they are not part of the change, and a range over them is fine).
   An added line is covered by a head-side range; a removed line by a base-side range. A line also counts when the range of the other
   side runs across it: a removed line has no new-side number, so a selection from the first to the last visible line of the hunk on the
   new side passes over it, and that covers it (its nearest numbered neighbours above and below are both covered; at the edge of the
   hunk the one neighbour that exists). The same holds for an added line under a base-side range. */

export interface Shown {
  kind: 'add' | 'del' | 'ctx';
  oldNo: number | null;
  newNo: number | null;
}

/** The lines of a hunk that have a number (its header and "no newline" marks are left out). */
export type Changed = Shown[];

export function shownLines(text: string): Changed {
  const out: Changed = [];
  for (const l of parseHunk(text)) if (l.kind === 'add' || l.kind === 'del' || l.kind === 'ctx') out.push({ kind: l.kind, oldNo: l.oldNo, newNo: l.newNo });
  return out;
}

/** The range-mark identity of a hunk's two sides (the same files the diff view marks lines in). */
export function unitFiles(u: Pick<Unit, 'path' | 'oldPath' | 'newPath'>): { head: CodeFile; base: CodeFile } {
  return {
    head: { path: u.newPath ?? u.path, side: 'head', repo: null, sha: null },
    base: { path: u.oldPath ?? u.path, side: 'base', repo: null, sha: null },
  };
}

/** True when the hunk changes at least one line and every changed line is covered. */
export function isCovered(lines: Changed, headSpans: readonly Span[], baseSpans: readonly Span[]): boolean {
  if (!lines.some((l) => l.kind !== 'ctx')) return false;
  for (let i = 0; i < lines.length; i++) {
    const l = lines[i]!;
    if (l.kind === 'ctx') continue;
    const add = l.kind === 'add';
    if (covers(add ? headSpans : baseSpans, (add ? l.newNo : l.oldNo) ?? -1)) continue;
    // Across: the other side's range runs over this line.
    const other = add ? baseSpans : headSpans;
    const no = (x: Shown) => (add ? x.oldNo : x.newNo);
    let prev: number | null = null;
    for (let j = i - 1; j >= 0 && prev === null; j--) prev = no(lines[j]!);
    let next: number | null = null;
    for (let j = i + 1; j < lines.length && next === null; j++) next = no(lines[j]!);
    if (prev === null && next === null) return false;
    if ((prev !== null && !covers(other, prev)) || (next !== null && !covers(other, next))) return false;
  }
  return true;
}

/** Marks that clear a hunk's lines: one unmark per side, from its first to its last numbered line. */
export function clearOps(lines: Changed): { side: 'head' | 'base'; from: number; to: number }[] {
  const out: { side: 'head' | 'base'; from: number; to: number }[] = [];
  const heads = lines.flatMap((l) => (l.newNo === null ? [] : [l.newNo]));
  const bases = lines.flatMap((l) => (l.oldNo === null ? [] : [l.oldNo]));
  if (heads.length > 0) out.push({ side: 'head', from: Math.min(...heads), to: Math.max(...heads) });
  if (bases.length > 0) out.push({ side: 'base', from: Math.min(...bases), to: Math.max(...bases) });
  return out;
}

/** Ids of the hunks whose changed lines are all covered by the marked ranges. */
export function coveredUnits(units: readonly Unit[], changed: ReadonlyMap<string, Changed>, spansOf: (f: CodeFile) => readonly Span[]): Set<string> {
  const out = new Set<string>();
  for (const u of units) {
    const ch = changed.get(u.id);
    if (!ch) continue;
    const f = unitFiles(u);
    if (isCovered(ch, spansOf(f.head), spansOf(f.base))) out.add(u.id);
  }
  return out;
}

/** The lines of every hunk unit, computed once per story. */
export function changedOf(units: readonly Unit[]): Map<string, Changed> {
  const m = new Map<string, Changed>();
  for (const u of units) if (u.unit === 'hunk') m.set(u.id, shownLines(u.text));
  return m;
}
