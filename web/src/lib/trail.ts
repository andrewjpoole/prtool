/** Pure helpers for rabbit-hole trails (tours): the depth stack, anchor windows, tree grouping. No DOM, no storage. */
import type { Group, StoryAnchor, StoryComment, Tour, TourStep, Unit } from './types';

export const MAX_DEPTH = 32;
/** Lines of context shown above and below a stop's anchor. */
export const CONTEXT_LINES = 8;
/** An anchor with no line range shows the top of the file, this many lines. */
export const NO_RANGE_LINES = 60;

/** The stack level of a step: absent or out of range counts as 0. */
export function depthOf(step: Pick<TourStep, 'depth'> | undefined): number {
  const d = step?.depth;
  return typeof d === 'number' && Number.isInteger(d) && d > 0 ? Math.min(d, MAX_DEPTH) : 0;
}

/** "Up": the nearest earlier stop with a smaller depth; null at depth 0 (nothing is above). */
export function upTarget(steps: readonly Pick<TourStep, 'depth'>[], index: number): number | null {
  if (!Number.isInteger(index) || index < 0 || index >= steps.length) return null;
  const here = depthOf(steps[index]);
  for (let i = index - 1; i >= 0; i--) if (depthOf(steps[i]) < here) return i;
  return null;
}

/** The chain of stops from the shallowest ancestor down to the current stop, as step indexes. */
export function breadcrumb(steps: readonly Pick<TourStep, 'depth'>[], index: number): number[] {
  if (!Number.isInteger(index) || index < 0 || index >= steps.length) return [];
  const chain = [index];
  for (let at = upTarget(steps, index); at !== null; at = upTarget(steps, at)) chain.push(at);
  return chain.reverse();
}

export interface Window {
  /** First and last line to fetch. */
  from: number;
  to: number;
  /** The anchor's own lines, to highlight; null when the anchor has no line range. */
  hlFrom: number | null;
  hlTo: number | null;
}

function lineNo(n: unknown): number | null {
  return typeof n === 'number' && Number.isInteger(n) && n >= 1 ? n : null;
}

/** The lines to fetch for an anchor: its range plus context above and below, never before line 1. */
export function anchorWindow(startLine: number | undefined, endLine: number | undefined, context = CONTEXT_LINES): Window {
  const start = lineNo(startLine);
  if (start === null) return { from: 1, to: NO_RANGE_LINES, hlFrom: null, hlTo: null };
  const end = Math.max(start, lineNo(endLine) ?? start);
  return { from: Math.max(1, start - context), to: end + context, hlFrom: start, hlTo: end };
}

/** The window cut to the file's real length (the server does this too). */
export function clampWindow(w: Window, totalLines: number): Window {
  const to = Math.max(0, Math.min(w.to, totalLines));
  return { ...w, to, from: Math.min(w.from, Math.max(1, to)) };
}

/** "L12", "L12-14" or "" for an anchor without lines. */
export function rangeLabel(a: Pick<StoryAnchor, 'startLine' | 'endLine'>): string {
  const s = lineNo(a.startLine);
  if (s === null) return '';
  const e = lineNo(a.endLine);
  return e !== null && e > s ? `L${s}-${e}` : `L${s}`;
}

export function shortSha(sha: string): string {
  return sha.slice(0, 7);
}

export type StepKind = 'anchor' | 'comment' | 'group';

export function stepKind(step: TourStep): StepKind {
  return step.anchor ? 'anchor' : step.commentId !== undefined ? 'comment' : 'group';
}

/** The code a stop shows: its own anchor, or the anchor of the comment it points at. */
export function effectiveAnchor(step: TourStep, comments: ReadonlyMap<string, StoryComment>): StoryAnchor | null {
  if (step.anchor) return step.anchor;
  if (step.commentId !== undefined) return comments.get(step.commentId)?.anchor ?? null;
  return null;
}

export function baseName(path: string): string {
  const i = path.lastIndexOf('/');
  return i < 0 ? path : path.slice(i + 1);
}

/** A short label for the stop list. */
export function stepLabel(step: TourStep, comments: ReadonlyMap<string, StoryComment>, groups: ReadonlyMap<string, Pick<Group, 'title'>>): string {
  const a = effectiveAnchor(step, comments);
  if (step.anchor) return `${baseName(step.anchor.path)} ${rangeLabel(step.anchor)}`.trim();
  if (step.commentId !== undefined) return a ? `Comment on ${baseName(a.path)} ${rangeLabel(a)}`.trim() : 'Comment';
  return `Group: ${groups.get(step.groupId ?? '')?.title ?? step.groupId ?? ''}`;
}

export interface TourGroups {
  byGroup: Map<string, Tour[]>;
  /** Tours without a group, or whose group is not in the tree. */
  top: Tour[];
}

/** Where each trail shows in the tree: under its group, else in the top-level section. */
export function toursByGroup(tours: readonly Tour[], groupIds: ReadonlySet<string>): TourGroups {
  const byGroup = new Map<string, Tour[]>();
  const top: Tour[] = [];
  for (const t of tours) {
    if (t.groupId !== undefined && groupIds.has(t.groupId)) {
      const list = byGroup.get(t.groupId) ?? [];
      list.push(t);
      byGroup.set(t.groupId, list);
    } else {
      top.push(t);
    }
  }
  return { byGroup, top };
}

/**
 * The diff unit that shows an anchor, if the anchor is in a file the PR changed (never for another repository).
 * The unit whose range contains the first line wins; otherwise the first unit of the file.
 */
export function findUnitForAnchor(units: readonly Unit[], anchor: StoryAnchor): Unit | null {
  if (anchor.source) return null;
  const base = anchor.side === 'base';
  const ofFile = units.filter((u) => (base ? (u.oldPath ?? u.path) : (u.newPath ?? u.path)) === anchor.path);
  if (ofFile.length === 0) return null;
  const line = lineNo(anchor.startLine);
  if (line !== null) {
    const hit = ofFile.find((u) => {
      const r = base ? u.old : u.new;
      return u.unit === 'hunk' && r !== null && r.count > 0 && line >= r.start && line < r.start + r.count;
    });
    if (hit) return hit;
  }
  return ofFile[0] ?? null;
}

/** An anchor a story can show: the shape the server accepts. Used before building a URL from story data. */
export function fileTargetOf(a: StoryAnchor): { path: string; side: 'head' | 'base'; repo?: string; sha?: string } {
  const t: { path: string; side: 'head' | 'base'; repo?: string; sha?: string } = { path: a.path, side: a.side === 'base' && !a.source ? 'base' : 'head' };
  if (a.source) {
    t.repo = `${a.source.owner}/${a.source.repo}`.toLowerCase();
    t.sha = a.source.sha.toLowerCase();
  }
  return t;
}

export type StopTarget =
  /** The stop's lines sit inside a diff hunk the story shows: the normal story view, scrolled to that card with the lines marked. */
  | { kind: 'diff'; unit: Unit; anchor: StoryAnchor }
  /** Anything else with an anchor: the standard file view. */
  | { kind: 'file'; anchor: StoryAnchor }
  | { kind: 'group'; groupId: string }
  | { kind: 'none' };

/** The hunk unit that holds the anchor's first line on the anchor's side; never for another repository or an anchor without lines. */
export function hunkForAnchor(units: readonly Unit[], anchor: StoryAnchor): Unit | null {
  if (anchor.source) return null;
  const line = lineNo(anchor.startLine);
  if (line === null) return null;
  const base = anchor.side === 'base';
  return (
    units.find((u) => {
      if (u.unit !== 'hunk' || (base ? (u.oldPath ?? u.path) : (u.newPath ?? u.path)) !== anchor.path) return false;
      const r = base ? u.old : u.new;
      return r !== null && r.count > 0 && line >= r.start && line < r.start + r.count;
    }) ?? null
  );
}

/** What the viewer shows for a stop. `hasCard` says whether the story view shows a card for a unit. */
export function stopTarget(step: TourStep, comments: ReadonlyMap<string, StoryComment>, units: readonly Unit[], hasCard: (unitId: string) => boolean): StopTarget {
  const anchor = effectiveAnchor(step, comments);
  if (anchor) {
    const unit = hunkForAnchor(units, anchor);
    return unit && hasCard(unit.id) ? { kind: 'diff', unit, anchor } : { kind: 'file', anchor };
  }
  if (step.groupId !== undefined) return { kind: 'group', groupId: step.groupId };
  return { kind: 'none' };
}

/** What a trail visits: files of the PR's repository (steps and origin) and groups (group steps and its own group). */
export function tourVisits(tour: Tour): { paths: Set<string>; groups: Set<string> } {
  const paths = new Set<string>();
  const groups = new Set<string>();
  if (tour.groupId !== undefined) groups.add(tour.groupId);
  if (tour.origin && !tour.origin.source) paths.add(tour.origin.path);
  for (const st of tour.steps) {
    if (st.anchor && !st.anchor.source) paths.add(st.anchor.path);
    if (st.groupId !== undefined) groups.add(st.groupId);
  }
  return { paths, groups };
}
