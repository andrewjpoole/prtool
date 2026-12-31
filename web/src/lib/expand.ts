import { parseHunk } from './hunk';
import type { Unit } from './types';

/** Where a hunk sits in both files. Ends are exclusive: the first line after the hunk. */
export interface Span {
  oldStart: number;
  newStart: number;
  oldEnd: number;
  newEnd: number;
}

export const STEP = 20;

export function spanOf(text: string): Span | null {
  const lines = parseHunk(text);
  const head = lines.find((l) => l.kind === 'hunk');
  if (!head) return null;
  const m = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(head.code);
  if (!m) return null;
  const oldStart = Number(m[1]);
  const newStart = Number(m[2]);
  const oldN = lines.filter((l) => l.kind === 'ctx' || l.kind === 'del').length;
  const newN = lines.filter((l) => l.kind === 'ctx' || l.kind === 'add').length;
  return { oldStart, newStart, oldEnd: oldStart + oldN, newEnd: newStart + newN };
}

/** Hunks of a modified file (both sides exist); added and deleted files have nothing to reveal. */
export function expandable(u: Unit): boolean {
  return u.unit === 'hunk' && !!u.old && !!u.new && u.old.count + u.new.count > 0 && u.kind !== 'add' && u.kind !== 'delete';
}

export interface Room {
  before: number;
  /** Infinity while the file length is unknown. */
  after: number;
}

/**
 * How many unchanged lines can be revealed above and below a hunk: up to the neighbouring hunk of the same file, or the file's edge.
 * `total` is the length of the new file, or null when it has not been read yet.
 */
export function roomAround(unit: Unit, all: readonly Unit[], total: number | null): Room {
  const me = spanOf(unit.text);
  if (!me) return { before: 0, after: 0 };
  const file = unit.newPath ?? unit.path;
  let prevEnd = 1;
  let nextStart: number | null = null;
  for (const u of all) {
    if (u.id === unit.id || !expandable(u) || (u.newPath ?? u.path) !== file) continue;
    const s = spanOf(u.text);
    if (!s) continue;
    if (s.newStart < me.newStart) prevEnd = Math.max(prevEnd, s.newEnd);
    else if (s.newStart >= me.newEnd) nextStart = nextStart === null ? s.newStart : Math.min(nextStart, s.newStart);
  }
  const limit = nextStart ?? (total === null ? Number.POSITIVE_INFINITY : total + 1);
  return { before: Math.max(0, me.newStart - prevEnd), after: Math.max(0, limit - me.newEnd) };
}

/** The next amount to show after pressing "show more": one step, never past what is there. */
export const stepReveal = (current: number, room: number, step = STEP): number => Math.min(room, current + step);

/** The hunk text with `before` lines of the new file above it and `after` below, as context lines; numbers in the header stay right. */
export function extendText(text: string, before: readonly string[], after: readonly string[]): string {
  if (before.length === 0 && after.length === 0) return text;
  const lines = parseHunk(text);
  const span = spanOf(text);
  if (!span) return text;
  const body = text.split('\n');
  if (body.length > 1 && body[body.length - 1] === '') body.pop();
  const headerAt = body.findIndex((l) => l.startsWith('@@'));
  const oldN = span.oldEnd - span.oldStart + before.length + after.length;
  const newN = span.newEnd - span.newStart + before.length + after.length;
  const header = `@@ -${span.oldStart - before.length},${oldN} +${span.newStart - before.length},${newN} @@`;
  void lines;
  return [...body.slice(0, headerAt), header, ...before.map((l) => ` ${l}`), ...body.slice(headerAt + 1), ...after.map((l) => ` ${l}`)].join('\n');
}

/** What a bookmark jump needs revealed: lines above or below one hunk of the file. */
export interface Reveal {
  unitId: string;
  dir: 'before' | 'after';
  /** Lines to have shown on that side. */
  count: number;
}

/** For lines outside every hunk of a modified file: which hunk to reveal them from, and how far. Unchanged lines have the same text in both files, so distances match on either side. */
export function revealFor(side: 'head' | 'base', from: number, to: number, file: readonly Unit[]): Reveal | null {
  const spans = file
    .filter(expandable)
    .map((u) => ({ u, s: spanOf(u.text) }))
    .filter((x): x is { u: Unit; s: Span } => x.s !== null)
    .map(({ u, s }) => ({ u, start: side === 'head' ? s.newStart : s.oldStart, end: side === 'head' ? s.newEnd : s.oldEnd }))
    .sort((a, b) => a.start - b.start);
  const first = spans[0];
  if (!first) return null;
  if (to < first.start) return { unitId: first.u.id, dir: 'before', count: first.start - from };
  let prev = first;
  for (const x of spans) {
    if (x.start > from) break;
    prev = x;
  }
  return { unitId: prev.u.id, dir: 'after', count: to - prev.end + 1 };
}
