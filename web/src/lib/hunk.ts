export type HunkLineKind = 'hunk' | 'add' | 'del' | 'ctx' | 'noeol';

export interface HunkLine {
  kind: HunkLineKind;
  /** '+', '-', ' ' or '' (header and "no newline" lines). */
  marker: string;
  /** The line without its marker. */
  code: string;
  oldNo: number | null;
  newNo: number | null;
}

const HEADER = /^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@/;

/** Splits hunk text into lines with gutter numbers from the @@ header. Text before any header is numbered from 1. */
export function parseHunk(text: string): HunkLine[] {
  const raw = text.split('\n');
  if (raw.length > 1 && raw[raw.length - 1] === '') raw.pop();
  const out: HunkLine[] = [];
  let oldNo = 1;
  let newNo = 1;
  for (const r of raw) {
    const line = r.endsWith('\r') ? r.slice(0, -1) : r;
    const h = HEADER.exec(line);
    if (h) {
      oldNo = Number(h[1]);
      newNo = Number(h[3]);
      out.push({ kind: 'hunk', marker: '', code: line, oldNo: null, newNo: null });
    } else if (line.startsWith('\\')) {
      out.push({ kind: 'noeol', marker: '', code: line, oldNo: null, newNo: null });
    } else if (line.startsWith('+')) {
      out.push({ kind: 'add', marker: '+', code: line.slice(1), oldNo: null, newNo: newNo++ });
    } else if (line.startsWith('-')) {
      out.push({ kind: 'del', marker: '-', code: line.slice(1), oldNo: oldNo++, newNo: null });
    } else {
      out.push({ kind: 'ctx', marker: ' ', code: line.startsWith(' ') ? line.slice(1) : line, oldNo: oldNo++, newNo: newNo++ });
    }
  }
  return out;
}

export interface Streams {
  head: string[];
  base: string[];
  /** For each diff line: where its code sits in a stream, or null (header and no-newline lines). */
  index: ({ stream: 'head' | 'base'; at: number } | null)[];
}

/**
 * A hunk is partial code. Tokenise the head (context + added) and base (context + removed) separately.
 * Context lines are taken from the head stream.
 */
export function splitStreams(lines: readonly HunkLine[]): Streams {
  const head: string[] = [];
  const base: string[] = [];
  const index: Streams['index'] = [];
  for (const l of lines) {
    if (l.kind === 'add') {
      index.push({ stream: 'head', at: head.length });
      head.push(l.code);
    } else if (l.kind === 'del') {
      index.push({ stream: 'base', at: base.length });
      base.push(l.code);
    } else if (l.kind === 'ctx') {
      index.push({ stream: 'head', at: head.length });
      head.push(l.code);
      base.push(l.code);
    } else {
      index.push(null);
    }
  }
  return { head, base, index };
}

export const MAX_HIGHLIGHT_LINES = 5000;
export const MAX_HIGHLIGHT_LINE_LENGTH = 3000;

export function canHighlight(lines: readonly HunkLine[]): boolean {
  if (lines.length > MAX_HIGHLIGHT_LINES) return false;
  return lines.every((l) => l.code.length <= MAX_HIGHLIGHT_LINE_LENGTH);
}
