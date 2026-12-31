import { spanOf } from './expand';
import type { Unit } from './types';

/** GitHub takes comments only on lines of the diff (inside a hunk). `side` RIGHT is the new file, LEFT the old one. */
export function inDiff(units: readonly Unit[], path: string, side: 'LEFT' | 'RIGHT', n: number): boolean {
  for (const u of units) {
    if (u.unit !== 'hunk') continue;
    const s = spanOf(u.text);
    if (!s) continue;
    const here = side === 'RIGHT' ? u.newPath : u.oldPath;
    if (here !== path) continue;
    const [a, b] = side === 'RIGHT' ? [s.newStart, s.newEnd] : [s.oldStart, s.oldEnd];
    if (n >= a && n < b) return true;
  }
  return false;
}
