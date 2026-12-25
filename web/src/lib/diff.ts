export type LineKind = 'add' | 'del' | 'hunk' | 'ctx' | 'meta';

export interface DiffLine {
  kind: LineKind;
  text: string;
}

/** Splits unit text into lines with a colour class. Whole-file units are shown as plain header text. */
export function parseDiff(text: string, isHunk: boolean): DiffLine[] {
  const raw = text.split('\n');
  if (raw.length > 1 && raw[raw.length - 1] === '') raw.pop();
  return raw.map((r) => {
    const line = r.endsWith('\r') ? r.slice(0, -1) : r;
    if (!isHunk) return { kind: 'meta', text: line };
    if (line.startsWith('@@')) return { kind: 'hunk', text: line };
    if (line.startsWith('+')) return { kind: 'add', text: line };
    if (line.startsWith('-')) return { kind: 'del', text: line };
    return { kind: 'ctx', text: line };
  });
}

export function formatRange(r: { start: number; count: number } | null, sign: '-' | '+'): string {
  return r ? `${sign}${r.start},${r.count}` : `${sign}0,0`;
}
