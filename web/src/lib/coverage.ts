import { parseHunk } from './hunk';
import { fullyCovers, normalise, type CodeFile, type Span } from './ranges';
import type { Unit } from './types';

/* A hunk counts as reviewed by lines when every line it changes is inside marked line ranges.
   "Every line" means the changed lines: added lines on the new (head) side, removed lines on the old (base) side.
   Context lines are not counted: they are not part of the change, and they exist on both sides. */

export interface Changed {
  head: Span[];
  base: Span[];
}

/** The added (head) and removed (base) line numbers of a hunk, as merged spans. */
export function changedSpans(text: string): Changed {
  const head: Span[] = [];
  const base: Span[] = [];
  for (const l of parseHunk(text)) {
    if (l.kind === 'add' && l.newNo !== null) head.push([l.newNo, l.newNo]);
    else if (l.kind === 'del' && l.oldNo !== null) base.push([l.oldNo, l.oldNo]);
  }
  return { head: normalise(head), base: normalise(base) };
}

/** The range-mark identity of a hunk's two sides (the same files the diff view marks lines in). */
export function unitFiles(u: Pick<Unit, 'path' | 'oldPath' | 'newPath'>): { head: CodeFile; base: CodeFile } {
  return {
    head: { path: u.newPath ?? u.path, side: 'head', repo: null, sha: null },
    base: { path: u.oldPath ?? u.path, side: 'base', repo: null, sha: null },
  };
}

/** True when the hunk changes at least one line and every changed line is covered. */
export function isCovered(ch: Changed, headSpans: readonly Span[], baseSpans: readonly Span[]): boolean {
  if (ch.head.length === 0 && ch.base.length === 0) return false;
  return ch.head.every(([a, b]) => fullyCovers(headSpans, a, b)) && ch.base.every(([a, b]) => fullyCovers(baseSpans, a, b));
}

/** Marks that clear a hunk's lines: one unmark per side, from its first to its last changed line. */
export function clearOps(ch: Changed): { side: 'head' | 'base'; from: number; to: number }[] {
  const out: { side: 'head' | 'base'; from: number; to: number }[] = [];
  if (ch.head.length > 0) out.push({ side: 'head', from: ch.head[0]![0], to: ch.head[ch.head.length - 1]![1] });
  if (ch.base.length > 0) out.push({ side: 'base', from: ch.base[0]![0], to: ch.base[ch.base.length - 1]![1] });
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

/** Changed lines of every hunk unit, computed once per story. */
export function changedOf(units: readonly Unit[]): Map<string, Changed> {
  const m = new Map<string, Changed>();
  for (const u of units) if (u.unit === 'hunk') m.set(u.id, changedSpans(u.text));
  return m;
}
