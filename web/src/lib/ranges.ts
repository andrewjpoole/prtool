/** Reviewed line ranges: the pure logic (spans, selection) behind the "Lines reviewed" marks. */

/** Inclusive, 1-based. */
export type Span = readonly [number, number];

export type Side = 'head' | 'base';

/** The identity of a file for range marks. `repo` is lower-case `owner/repo`; both repo and sha are null for a touched file. */
export interface CodeFile {
  path: string;
  side: Side;
  repo: string | null;
  sha: string | null;
}

export interface ReviewedRangeFile extends CodeFile {
  ranges: Span[];
}

export function fileKey(f: CodeFile): string {
  return JSON.stringify([f.side, f.repo === null ? null : f.repo.toLowerCase(), f.sha === null ? null : f.sha.toLowerCase(), f.path]);
}

/** Sorts, drops anything that is not a whole-number span, and merges spans that overlap or touch. */
export function normalise(spans: readonly (readonly [number, number])[]): Span[] {
  const ok = spans.filter(([a, b]) => Number.isInteger(a) && Number.isInteger(b) && a >= 1 && b >= a).map(([a, b]) => [a, b] as [number, number]);
  ok.sort((x, y) => x[0] - y[0] || x[1] - y[1]);
  const out: [number, number][] = [];
  for (const [a, b] of ok) {
    const last = out[out.length - 1];
    if (last && a <= last[1] + 1) last[1] = Math.max(last[1], b);
    else out.push([a, b]);
  }
  return out;
}

/** Marks (union) or unmarks (subtract) lines from..to. Unmarking the middle of a span splits it. */
export function applyOp(spans: readonly Span[], op: 'mark' | 'unmark', from: number, to: number): Span[] {
  const lo = Math.min(from, to);
  const hi = Math.max(from, to);
  if (op === 'mark') return normalise([...spans, [lo, hi]]);
  const out: [number, number][] = [];
  for (const [a, b] of spans) {
    if (b < lo || a > hi) out.push([a, b]);
    else {
      if (a < lo) out.push([a, lo - 1]);
      if (b > hi) out.push([hi + 1, b]);
    }
  }
  return normalise(out);
}

/** Is line n inside a span? (Binary search; spans are normalised.) */
export function covers(spans: readonly Span[], n: number): boolean {
  let lo = 0;
  let hi = spans.length - 1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    const [a, b] = spans[mid]!;
    if (n < a) hi = mid - 1;
    else if (n > b) lo = mid + 1;
    else return true;
  }
  return false;
}

/** Is every line from..to reviewed? */
export function fullyCovers(spans: readonly Span[], from: number, to: number): boolean {
  const lo = Math.min(from, to);
  const hi = Math.max(from, to);
  return spans.some(([a, b]) => a <= lo && b >= hi);
}

/** How many lines of from..to are reviewed. */
export function countIn(spans: readonly Span[], from: number, to: number): number {
  let n = 0;
  for (const [a, b] of spans) {
    const s = Math.max(a, from);
    const e = Math.min(b, to);
    if (e >= s) n += e - s + 1;
  }
  return n;
}

export function countLines(spans: readonly Span[]): number {
  return spans.reduce((n, [a, b]) => n + (b - a + 1), 0);
}

/** "line 12" or "lines 12–24" (en dash). */
export function linesLabel(from: number, to: number): string {
  const lo = Math.min(from, to);
  const hi = Math.max(from, to);
  return lo === hi ? `line ${lo}` : `lines ${lo}–${hi}`;
}

/** The `reviewedRanges` member of a story, as far as it is well formed; anything else is ignored. */
export function parseRangeFiles(raw: unknown): ReviewedRangeFile[] {
  if (!Array.isArray(raw)) return [];
  const out: ReviewedRangeFile[] = [];
  for (const e of raw) {
    if (!e || typeof e !== 'object') continue;
    const o = e as Record<string, unknown>;
    const { path, side, repo, sha, ranges } = o;
    if (typeof path !== 'string' || (side !== 'head' && side !== 'base') || !Array.isArray(ranges)) continue;
    if (repo !== null && repo !== undefined && typeof repo !== 'string') continue;
    if (sha !== null && sha !== undefined && typeof sha !== 'string') continue;
    out.push({ path, side, repo: repo ?? null, sha: sha ?? null, ranges: parseSpans(ranges) });
  }
  return out;
}

export function parseSpans(raw: unknown): Span[] {
  if (!Array.isArray(raw)) return [];
  const spans: [number, number][] = [];
  for (const s of raw) if (Array.isArray(s) && s.length === 2 && typeof s[0] === 'number' && typeof s[1] === 'number') spans.push([s[0], s[1]]);
  return normalise(spans);
}

/* ---------- selection ---------- */

/** One selected run of lines in one code view (`scope` names the card or file view, so two views of one file do not both show it). */
export interface Selection {
  file: CodeFile;
  scope: string;
  anchor: number;
  head: number;
}

export function selSpan(s: Pick<Selection, 'anchor' | 'head'>): Span {
  return s.anchor <= s.head ? [s.anchor, s.head] : [s.head, s.anchor];
}

/** A plain click on a line number: a new one-line selection; a click on the only selected line clears it. */
export function clickLine(cur: Selection | null, file: CodeFile, scope: string, n: number): Selection | null {
  if (cur && sameView(cur, file, scope) && cur.anchor === n && cur.head === n) return null;
  return { file, scope, anchor: n, head: n };
}

/** Shift+click (or dragging, or shift+arrow): extend from the anchor of the selection in the same view; start fresh otherwise. */
export function extendTo(cur: Selection | null, file: CodeFile, scope: string, n: number, from?: number): Selection {
  if (cur && sameView(cur, file, scope)) return { ...cur, head: n };
  const start = from ?? n;
  return { file, scope, anchor: start, head: n };
}

export function sameView(s: Selection, file: CodeFile, scope: string): boolean {
  return s.scope === scope && fileKey(s.file) === fileKey(file);
}

/** The line numbers (sorted) of a view, and the neighbour of `n` in direction `dir`; stays put at the ends. */
export function neighbour(numbers: readonly number[], n: number, dir: 1 | -1): number {
  const i = numbers.indexOf(n);
  if (i < 0) return numbers[0] ?? n;
  return numbers[Math.min(numbers.length - 1, Math.max(0, i + dir))] ?? n;
}
