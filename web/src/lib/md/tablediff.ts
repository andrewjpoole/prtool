import type { Cell, TableModel } from './blocks';
import { lcsPairs } from './align';
import { normalise } from './blocks';

/** Row and cell level diff of two tables. Pure. */

export type CellStatus = 'same' | 'changed' | 'added' | 'removed';

export interface TRow {
  status: 'same' | 'added' | 'removed' | 'changed';
  head: boolean;
  old?: Cell[];
  new?: Cell[];
  /** One entry per column of the wider side. */
  cells: CellStatus[];
}

const rowKey = (r: readonly Cell[]) => r.map((c) => normalise(c.text)).join('\u0000');

function cellStatuses(o: readonly Cell[] | undefined, n: readonly Cell[] | undefined, cols: number): CellStatus[] {
  const out: CellStatus[] = [];
  for (let c = 0; c < cols; c++) {
    const x = o?.[c];
    const y = n?.[c];
    out.push(x && y ? (x.text === y.text ? 'same' : 'changed') : y ? 'added' : 'removed');
  }
  return out;
}

export function columns(o: TableModel, n: TableModel): number {
  return Math.max(o.head.length, n.head.length, ...o.rows.map((r) => r.length), ...n.rows.map((r) => r.length));
}

/** Two rows are "the same row, edited" if at least one cell is unchanged. */
function sharesCell(o: readonly Cell[], n: readonly Cell[]): boolean {
  return o.some((c, i) => n[i] !== undefined && normalise(n[i]!.text) === normalise(c.text));
}

export function diffTables(o: TableModel, n: TableModel): TRow[] {
  const cols = columns(o, n);
  const rows: TRow[] = [];
  const head = cellStatuses(o.head, n.head, cols);
  rows.push({ status: head.every((s) => s === 'same') ? 'same' : 'changed', head: true, old: o.head, new: n.head, cells: head });
  const anchors = lcsPairs(o.rows, n.rows, (x, y) => rowKey(x) === rowKey(y));
  anchors.push([o.rows.length, n.rows.length]);
  let i = 0;
  let j = 0;
  const gap = (oldRows: Cell[][], newRows: Cell[][]) => {
    const pairs = lcsPairs(oldRows, newRows, sharesCell);
    let p = 0;
    let q = 0;
    for (const [pi, qj] of [...pairs, [oldRows.length, newRows.length]] as [number, number][]) {
      for (; p < pi; p++) rows.push({ status: 'removed', head: false, old: oldRows[p]!, cells: cellStatuses(oldRows[p], undefined, cols) });
      for (; q < qj; q++) rows.push({ status: 'added', head: false, new: newRows[q]!, cells: cellStatuses(undefined, newRows[q], cols) });
      if (pi < oldRows.length && qj < newRows.length) {
        rows.push({ status: 'changed', head: false, old: oldRows[pi]!, new: newRows[qj]!, cells: cellStatuses(oldRows[pi], newRows[qj], cols) });
        p++;
        q++;
      }
    }
  };
  for (const [ai, bj] of anchors) {
    gap(o.rows.slice(i, ai), n.rows.slice(j, bj));
    if (ai < o.rows.length && bj < n.rows.length) {
      const cs = cellStatuses(o.rows[ai], n.rows[bj], cols);
      rows.push({ status: cs.every((s) => s === 'same') ? 'same' : 'changed', head: false, old: o.rows[ai]!, new: n.rows[bj]!, cells: cs });
    }
    i = ai + 1;
    j = bj + 1;
  }
  return rows;
}
