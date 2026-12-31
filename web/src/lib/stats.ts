import type { Change, ChangeClass, Unit } from './types';

/** Classes in column order. */
export const STAT_CLASSES: readonly ChangeClass[] = ['significant', 'supporting', 'trivial'];

export interface StatRow {
  /** Directory, "(root)" for files at the top level. */
  dir: string;
  /** Lines changed (added + removed) per class. */
  lines: Record<ChangeClass, number>;
  /** Lines of hunks that no classed change covers. */
  unclassed: number;
  total: number;
  files: number;
  /** Share of the PR's changed lines, 0 to 100 (exact). */
  share: number;
  /** The share as shown: whole numbers that add up, or "<1%" for a tiny non-zero share. */
  pct: string;
}

export interface Stats {
  rows: StatRow[];
  totalRow: StatRow;
  hasUnclassed: boolean;
}

export const ROOT = '(root)';

/** The path a file is known by: its new path (a rename counts under it), or the old one when deleted. */
export function pathOfUnit(u: Pick<Unit, 'kind' | 'path' | 'oldPath' | 'newPath'>): string {
  return u.kind === 'delete' ? (u.oldPath ?? u.path) : (u.newPath ?? u.path);
}

/** The directory of a path cut at `depth` segments (depth 1: the top-level directory). */
export function dirOf(path: string, depth: number): string {
  const parts = path.split('/').filter((p) => p.length > 0);
  const dirs = parts.slice(0, -1);
  if (dirs.length === 0) return ROOT;
  return dirs.slice(0, Math.max(1, depth)).join('/');
}

/** The class a unit's lines count under: the most significant class of the changes covering it, or null. */
export function classOfUnit(changes: readonly Pick<Change, 'class'>[] | undefined): ChangeClass | null {
  let best = -1;
  for (const c of changes ?? []) {
    const i = c.class ? STAT_CLASSES.indexOf(c.class) : -1;
    if (i >= 0 && (best < 0 || i < best)) best = i;
  }
  return best < 0 ? null : STAT_CLASSES[best]!;
}

/**
 * Whole percentages that add up to 100 (largest remainder). A non-zero share under 1% is shown as "<1%" and takes no
 * part of the 100, so rows still read as adding up to about 100.
 */
export function percentLabels(shares: readonly number[]): string[] {
  const big = shares.map((s, i) => ({ s, i })).filter((x) => x.s >= 1);
  const out: string[] = shares.map((s) => (s > 0 ? '<1%' : '0%'));
  const sum = big.reduce((a, x) => a + x.s, 0);
  if (big.length === 0) return out;
  const scaled = big.map((x) => ({ i: x.i, v: (x.s / sum) * 100 }));
  const floors = scaled.map((x) => Math.floor(x.v));
  let left = 100 - floors.reduce((a, b) => a + b, 0);
  const order = scaled.map((x, k) => ({ k, r: x.v - floors[k]! })).sort((a, b) => b.r - a.r || a.k - b.k);
  for (const o of order) {
    if (left <= 0) break;
    floors[o.k]!++;
    left--;
  }
  scaled.forEach((x, k) => (out[x.i] = `${floors[k]}%`));
  return out;
}

const blank = (dir: string): StatRow => ({ dir, lines: { significant: 0, supporting: 0, trivial: 0 }, unclassed: 0, total: 0, files: 0, share: 0, pct: '0%' });

export function computeStats(units: readonly Unit[], changesByUnit: ReadonlyMap<string, readonly Change[]>, depth: number): Stats {
  const rows = new Map<string, StatRow>();
  const fileSets = new Map<string, Set<string>>();
  const allFiles = new Set<string>();
  const total = blank('Total');
  for (const u of units) {
    const dir = dirOf(pathOfUnit(u), depth);
    const row = rows.get(dir) ?? blank(dir);
    rows.set(dir, row);
    (fileSets.get(dir) ?? fileSets.set(dir, new Set()).get(dir)!).add(u.fileId);
    allFiles.add(u.fileId);
    // Only hunks carry lines; a file-level unit (rename, binary, mode change) counts toward Files only.
    if (u.unit !== 'hunk') continue;
    const n = Math.max(0, u.added) + Math.max(0, u.removed);
    const cls = classOfUnit(changesByUnit.get(u.id));
    if (cls) {
      row.lines[cls] += n;
      total.lines[cls] += n;
    } else {
      row.unclassed += n;
      total.unclassed += n;
    }
    row.total += n;
    total.total += n;
  }
  for (const [dir, row] of rows) row.files = fileSets.get(dir)?.size ?? 0;
  total.files = allFiles.size;
  const list = [...rows.values()];
  for (const r of list) r.share = total.total > 0 ? (r.total / total.total) * 100 : 0;
  percentLabels(list.map((r) => r.share)).forEach((p, i) => (list[i]!.pct = p));
  total.share = total.total > 0 ? 100 : 0;
  total.pct = total.total > 0 ? '100%' : '0%';
  return { rows: list, totalRow: total, hasUnclassed: total.unclassed > 0 };
}

export type SortKey = 'dir' | 'significant' | 'supporting' | 'trivial' | 'unclassed' | 'files' | 'total';

export function sortRows(rows: readonly StatRow[], key: SortKey, dir: 'asc' | 'desc'): StatRow[] {
  const val = (r: StatRow): number | string => (key === 'dir' ? r.dir : key === 'files' ? r.files : key === 'total' ? r.total : key === 'unclassed' ? r.unclassed : r.lines[key]);
  const sign = dir === 'asc' ? 1 : -1;
  return [...rows].sort((a, b) => {
    const x = val(a);
    const y = val(b);
    const c = typeof x === 'string' ? x.localeCompare(y as string) : x - (y as number);
    return c !== 0 ? sign * c : a.dir.localeCompare(b.dir);
  });
}

export const STAT_DEPTHS = [1, 2, 3] as const;
export type StatDepth = (typeof STAT_DEPTHS)[number];

export function parseStatDepth(raw: string | null | undefined): StatDepth {
  const n = Number(raw);
  return STAT_DEPTHS.find((d) => d === n) ?? 1;
}
