import { alignBlocks, type Row, type RowStatus } from './align';
import { parseBlocks, type Block, type Cell, type TableModel } from './blocks';
import { applyDiff, domTokens, linkTargets, targetOf, toNodes } from './dom';
import { diffTables, type TRow } from './tablediff';
import { diffTokens, onlyWhitespace } from './worddiff';

export type Layout = 'side' | 'inline';

/** Is this file shown as markdown? */
export const isMarkdownPath = (path: string | null | undefined): boolean => !!path && /\.(md|markdown|mdx)$/i.test(path);

/** Rendered view is not offered above this size (lines): the raw view is shown instead. */
export const MAX_RENDER_LINES = 2000;
export const MAX_RENDER_BYTES = 250_000;

const el = (tag: string, cls?: string, text?: string): HTMLElement => {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text !== undefined) e.textContent = text;
  return e;
};

/* ---------- one block, or a pair of blocks ---------- */

interface Pair {
  oldNodes: Node[];
  newNodes: Node[];
  mergedNodes: Node[];
  /** The words did not change, only spacing (or only a link target did not: see `linkChanged`). */
  wsOnly: boolean;
  linkChanged: boolean;
}

function holder(nodes: Node[]): HTMLElement {
  const d = el('div');
  d.append(...nodes);
  return d;
}

/** Marks the words that differ between the rendered old and new block; returns three renderings of it. */
function diffNodes(oldHtml: string, newHtml: string): Pair {
  const mk = (html: string) => holder(toNodes(html));
  const o = mk(oldHtml);
  const n = mk(newHtml);
  const m = mk(newHtml);
  const ot = domTokens(o);
  const nt = domTokens(n);
  const os = ot.map((t) => t.str);
  const ns = nt.map((t) => t.str);
  const segs = diffTokens(os, ns);
  const wsOnly = onlyWhitespace({ old: os, new: ns, segs });
  // Link targets: same words, different address.
  const lo = linkTargets(o);
  const ln = linkTargets(n);
  const lm = linkTargets(m);
  let linkChanged = false;
  if (lo.length === ln.length) {
    lo.forEach((a, i) => {
      const b = ln[i]!;
      if (targetOf(a) !== targetOf(b)) {
        linkChanged = true;
        const tip = `Link target changed: ${targetOf(a)} → ${targetOf(b)}`;
        for (const x of [a, b, lm[i]!]) {
          x.classList.add('md-linkchg');
          x.setAttribute('title', tip);
        }
      }
    });
  }
  applyDiff(ot, segs, os, 'old');
  applyDiff(nt, segs, os, 'new');
  applyDiff(domTokens(m), segs, os, 'merged');
  return { oldNodes: Array.from(o.childNodes), newNodes: Array.from(n.childNodes), mergedNodes: Array.from(m.childNodes), wsOnly, linkChanged };
}

/* ---------- tables ---------- */

type TMode = 'old' | 'new' | 'merged';

const GLYPH: Record<RowStatus, { g: string; label: string }> = {
  same: { g: '', label: '' },
  ws: { g: '␣', label: 'Whitespace-only change' },
  added: { g: '+', label: 'Added' },
  removed: { g: '−', label: 'Removed' },
  changed: { g: '~', label: 'Changed' },
};

function glyph(status: RowStatus): HTMLElement {
  const g = el('span', 'md-glyph', GLYPH[status].g);
  if (GLYPH[status].label) {
    g.setAttribute('role', 'img');
    g.setAttribute('aria-label', GLYPH[status].label);
  }
  return g;
}

function cellContent(r: TRow, col: number, mode: TMode): { nodes: Node[]; cls: string; gap: boolean } {
  const o = r.old?.[col];
  const n = r.new?.[col];
  const st = r.cells[col]!;
  const whole = r.status === 'added' || r.status === 'removed';
  if (mode === 'new') {
    if (!n) return { nodes: o ? toNodes(o.html) : [], cls: 'md-gap', gap: true };
    if (st === 'changed' && o && !whole) return { nodes: diffNodes(o.html, n.html).newNodes, cls: 'md-cell-changed', gap: false };
    return { nodes: toNodes(n.html), cls: st === 'added' && !whole ? 'md-cell-added' : '', gap: false };
  }
  if (mode === 'old') {
    if (!o) return { nodes: n ? toNodes(n.html) : [], cls: 'md-gap', gap: true };
    if (st === 'changed' && n && !whole) return { nodes: diffNodes(o.html, n.html).oldNodes, cls: 'md-cell-changed', gap: false };
    return { nodes: toNodes(o.html), cls: st === 'removed' && !whole ? 'md-cell-removed' : '', gap: false };
  }
  // merged: the new cell with the old words put back, or whichever side has it
  if (o && n && st === 'changed') return { nodes: diffNodes(o.html, n.html).mergedNodes, cls: 'md-cell-changed', gap: false };
  if (n) return { nodes: toNodes(n.html), cls: st === 'added' && !whole ? 'md-cell-added' : '', gap: false };
  return { nodes: toNodes(o?.html ?? ''), cls: st === 'removed' && !whole ? 'md-cell-removed' : '', gap: false };
}

function tableDom(rows: TRow[], mode: TMode): HTMLElement {
  const table = el('table', 'md-table');
  const thead = el('thead');
  const tbody = el('tbody');
  for (const r of rows) {
    const present = mode === 'merged' || (mode === 'new' ? !!r.new : !!r.old);
    const tr = el('tr', `md-tr md-${r.status}${present ? '' : ' md-gaprow'}`);
    const first = el(r.head ? 'th' : 'td', 'md-rm');
    if (present) first.append(glyph(r.status));
    else first.setAttribute('aria-hidden', 'true');
    tr.append(first);
    for (let c = 0; c < r.cells.length; c++) {
      const { nodes, cls, gap } = cellContent(r, c, mode);
      const cell = el(r.head ? 'th' : 'td', cls);
      const src = r.new?.[c] ?? r.old?.[c];
      if (src?.align) cell.setAttribute('data-align', src.align);
      if (!present || gap) cell.setAttribute('aria-hidden', 'true');
      cell.append(...nodes);
      tr.append(cell);
    }
    (r.head ? thead : tbody).append(tr);
  }
  table.append(thead, tbody);
  return table;
}

const allRows = (t: TableModel, status: 'added' | 'removed'): TRow[] => {
  const cols = Math.max(t.head.length, ...t.rows.map((r) => r.length));
  const mk = (cells: Cell[], head: boolean): TRow => ({ status, head, [status === 'added' ? 'new' : 'old']: cells, cells: Array.from({ length: cols }, () => (status === 'added' ? 'added' : 'removed')) as TRow['cells'] });
  return [mk(t.head, true), ...t.rows.map((r) => mk(r, false))];
};

/* ---------- rows of the document ---------- */

interface Built {
  old: Node[];
  new: Node[];
  merged: Node[];
  status: RowStatus;
}

function buildRow(r: Row<Block>): Built {
  const o = r.old;
  const n = r.new;
  if (r.status === 'added' && n) {
    const nodes = n.table ? [tableDom(allRows(n.table, 'added'), 'new')] : toNodes(n.html);
    return { old: [], new: nodes, merged: n.table ? [tableDom(allRows(n.table, 'added'), 'new')] : toNodes(n.html), status: 'added' };
  }
  if (r.status === 'removed' && o) {
    return { old: o.table ? [tableDom(allRows(o.table, 'removed'), 'old')] : toNodes(o.html), new: [], merged: o.table ? [tableDom(allRows(o.table, 'removed'), 'old')] : toNodes(o.html), status: 'removed' };
  }
  if (o && n && o.table && n.table) {
    const rows = diffTables(o.table, n.table);
    const anyChange = rows.some((x) => x.status !== 'same');
    return { old: [tableDom(rows, 'old')], new: [tableDom(rows, 'new')], merged: [tableDom(rows, 'merged')], status: r.status === 'changed' || anyChange ? (anyChange ? 'changed' : 'ws') : r.status };
  }
  if (o && n && r.status === 'changed') {
    const p = diffNodes(o.html, n.html);
    // Different source, same words and same links: the reader should be told it is spacing only.
    return { old: p.oldNodes, new: p.newNodes, merged: p.mergedNodes, status: p.wsOnly && !p.linkChanged ? 'ws' : 'changed' };
  }
  if (o && n && r.status === 'ws') {
    // Same words, different spacing: show where.
    const p = diffNodes(o.html, n.html);
    return { old: p.oldNodes, new: p.newNodes, merged: p.mergedNodes, status: 'ws' };
  }
  const nodes = () => toNodes((n ?? o)!.html);
  return { old: o ? toNodes(o.html) : [], new: n ? nodes() : [], merged: nodes(), status: r.status };
}

function note(status: RowStatus): HTMLElement | null {
  return status === 'ws' ? el('div', 'md-note', 'Whitespace-only change: the text reads the same.') : null;
}

function body(nodes: Node[], status: RowStatus): HTMLElement {
  const b = el('div', 'md-body');
  const nt = note(status);
  if (nt) b.append(nt);
  b.append(...nodes);
  return b;
}

export interface DiffStats {
  added: number;
  removed: number;
  changed: number;
  ws: number;
}

/** The lines of a rendered row in the text it was built from: 1-based, inclusive; null where the row has no such side. */
export interface RowSpan {
  old: [number, number] | null;
  new: [number, number] | null;
}

const spanOf = (b: Block | undefined): [number, number] | null => (b ? [b.from + 1, b.to + 1] : null);

/** The spans of the rows of a rendered change, without building any DOM. */
export function diffSpans(oldText: string, newText: string): RowSpan[] {
  return alignBlocks(parseBlocks(oldText), parseBlocks(newText)).map((r) => ({ old: spanOf(r.old), new: spanOf(r.new) }));
}

/** Builds the rendered change view for an old and a new markdown text. Each row is followed by an empty `.md-slot` (threads of comments are mounted there). */
export function buildDiff(oldText: string, newText: string, layout: Layout): { root: HTMLElement; stats: DiffStats; spans: RowSpan[] } {
  const rows = alignBlocks(parseBlocks(oldText), parseBlocks(newText));
  const root = el('div', `md-diff md-${layout}`);
  const stats: DiffStats = { added: 0, removed: 0, changed: 0, ws: 0 };
  const spans: RowSpan[] = [];
  if (layout === 'side') {
    const head = el('div', 'md-row md-heads');
    head.append(el('div', 'md-cell md-head', 'Before'), el('div', 'md-cell md-head', 'After'));
    root.append(head);
  }
  for (const r of rows) {
    const b = buildRow(r);
    if (b.status === 'added') stats.added++;
    else if (b.status === 'removed') stats.removed++;
    else if (b.status === 'changed') stats.changed++;
    else if (b.status === 'ws') stats.ws++;
    const row = el('div', `md-row md-${b.status}`);
    row.setAttribute('data-status', b.status);
    if (r.old) row.setAttribute('data-old-line', String(r.old.from + 1));
    if (r.new) row.setAttribute('data-new-line', String(r.new.from + 1));
    if (layout === 'inline') {
      const g = el('div', 'md-gutter');
      g.append(glyph(b.status));
      row.append(g, body(b.status === 'removed' ? b.old : b.merged, b.status));
    } else {
      const side = (cls: string, nodes: Node[], has: boolean, st: RowStatus) => {
        const c = el('div', `md-cell ${cls}${has ? '' : ' md-spacer'}`);
        if (!has) {
          c.setAttribute('aria-hidden', 'true');
          return c;
        }
        const g = el('div', 'md-gutter');
        g.append(glyph(st));
        c.append(g, body(nodes, st === 'ws' ? 'ws' : 'same'));
        return c;
      };
      row.append(side('md-old', b.old, !!r.old, b.status === 'added' ? 'same' : b.status), side('md-new', b.new, !!r.new, b.status === 'removed' ? 'same' : b.status));
    }
    root.append(row, el('div', 'md-slot'));
    spans.push({ old: spanOf(r.old), new: spanOf(r.new) });
  }
  if (rows.length === 0) root.append(el('p', 'muted', 'This markdown file is empty.'));
  return { root, stats, spans };
}

/** The line span (1-based, inclusive) of each block of a document, in the order `buildDoc` builds them. */
export function docSpans(text: string): [number, number][] {
  return parseBlocks(text).map((b) => [b.from + 1, b.to + 1]);
}

/** A whole document, rendered (no changes). Each block is in its own `.md-blk`, followed by an empty `.md-slot` for comment threads. */
export function buildDoc(text: string): HTMLElement {
  const root = el('div', 'md-doc');
  const blocks = parseBlocks(text);
  for (const b of blocks) {
    const w = el('div', 'md-blk');
    if (b.table) w.append(tableDom(allRows(b.table, 'added').map((r) => ({ ...r, status: 'same' as const, old: r.new, cells: r.cells.map(() => 'same' as const) })), 'new'));
    else w.append(...toNodes(b.html));
    root.append(w, el('div', 'md-slot'));
  }
  if (blocks.length === 0) root.append(el('p', 'muted', 'This markdown file is empty.'));
  return root;
}
