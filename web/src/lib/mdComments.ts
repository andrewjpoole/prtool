import { anchorLine, type Thread } from './comments';
import type { RowSpan } from './md/build';

/* Comment threads in the rendered markdown view: each thread goes under the block whose source lines contain the line it is anchored to. */

export interface Placed {
  /** Threads under each row (by row index). */
  byRow: Map<number, Thread[]>;
  /** Threads the view cannot put under a block: outdated, or on a line no block covers (front matter gaps, blank lines between blocks). */
  unmapped: Thread[];
}

/**
 * `rows` are the spans of the rendered rows in absolute line numbers of the file (old side and new side). A thread on the new side (RIGHT)
 * goes to the row whose new span holds its end line; a thread on the old side (LEFT) to the row whose old span holds it.
 */
export function assignThreads(rows: readonly RowSpan[], threads: readonly Thread[]): Placed {
  const byRow = new Map<number, Thread[]>();
  const unmapped: Thread[] = [];
  for (const t of threads) {
    const line = anchorLine(t);
    if (line === null) {
      unmapped.push(t);
      continue;
    }
    const at = rows.findIndex((r) => {
      const sp = t.side === 'RIGHT' ? r.new : r.old;
      return sp !== null && line >= sp[0] && line <= sp[1];
    });
    if (at < 0) unmapped.push(t);
    else byRow.set(at, [...(byRow.get(at) ?? []), t]);
  }
  return { byRow, unmapped };
}

/** Moves spans from numbers inside a text (1 = its first line) to numbers in the file, given the file line of the text's first line on each side. */
export function shiftSpans(rows: readonly RowSpan[], oldFirst: number | null, newFirst: number | null): RowSpan[] {
  const mv = (s: [number, number] | null, first: number | null): [number, number] | null => (s === null || first === null ? null : [s[0] + first - 1, s[1] + first - 1]);
  return rows.map((r) => ({ old: mv(r.old, oldFirst), new: mv(r.new, newFirst) }));
}
