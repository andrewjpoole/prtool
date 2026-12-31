import type { Bookmark } from './bookmarks';
import { revealFor, type Reveal } from './expand';
import type { Unit } from './types';

export type Resolved =
  /** The lines are inside a hunk of the story: scroll to them in that card's diff. */
  | { kind: 'hunk'; unitId: string; side: 'head' | 'base'; from: number; to: number }
  /** A modified file, lines outside every hunk: reveal them as context lines next to the nearest hunk, in place. */
  | ({ kind: 'reveal'; side: 'head' | 'base'; from: number; to: number } & Reveal)
  /** A touched file with no lines to reveal from (binary, rename only): show the whole file inside its card. */
  | { kind: 'whole'; unitId: string }
  /** A file the PR did not change, or another repository's: the whole-file page. */
  | { kind: 'page' };

const pathOf = (u: Pick<Unit, 'path' | 'oldPath' | 'newPath'>, side: 'head' | 'base'): string | null => (side === 'head' ? (u.newPath ?? null) : (u.oldPath ?? null));

/** Where a bookmark can be shown. Only the PR's own repository can be in the diff; the head side is the new lines, the base side the old. */
export function resolveBookmark(b: Pick<Bookmark, 'path' | 'side' | 'repo' | 'from' | 'to'>, units: readonly Unit[], pr: { owner: string; repo: string }): Resolved {
  if (b.repo !== null && b.repo.toLowerCase() !== `${pr.owner}/${pr.repo}`.toLowerCase()) return { kind: 'page' };
  const ofFile = units.filter((u) => (pathOf(u, b.side) ?? (u.unit === 'hunk' ? null : u.path)) === b.path);
  if (ofFile.length === 0) return { kind: 'page' };
  for (const u of ofFile) {
    const r = b.side === 'head' ? u.new : u.old;
    if (u.unit !== 'hunk' || !r || r.count <= 0) continue;
    const last = r.start + r.count - 1;
    if (b.from >= r.start && b.from <= last) return { kind: 'hunk', unitId: u.id, side: b.side, from: b.from, to: Math.min(b.to, last) };
  }
  const rv = revealFor(b.side, b.from, b.to, ofFile);
  if (rv) return { kind: 'reveal', side: b.side, from: b.from, to: b.to, ...rv };
  return { kind: 'whole', unitId: ofFile[0]!.id };
}

/** The sentence announced after a jump. */
export const jumpedText = (path: string, from: number, to: number): string => `Jumped to ${path}:${from === to ? from : `${from}-${to}`}`;
