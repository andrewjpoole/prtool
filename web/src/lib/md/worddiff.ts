/** Word-level diff for the text of one changed block. Pure. */

export const TOKEN = /\s+|[\p{L}\p{N}_]+|[^\s\p{L}\p{N}_]/gu;

export function tokenize(s: string): string[] {
  return s.match(TOKEN) ?? [];
}

export const isSpace = (t: string): boolean => /^\s+$/.test(t);

export type Op = 'eq' | 'del' | 'ins';
export interface Seg {
  op: Op;
  /** Indexes into the old and new token lists (half-open), so callers can map back to DOM positions. */
  a: [number, number];
  b: [number, number];
}

const MAX_CELLS = 4_000_000;

/**
 * Edit script between two token lists: equal runs, deleted runs (old only) and inserted runs (new only).
 * Common ends are cut first. A huge middle is not diffed word by word: it becomes one delete and one insert.
 */
export function diffTokens(a: readonly string[], b: readonly string[]): Seg[] {
  let pre = 0;
  while (pre < a.length && pre < b.length && a[pre] === b[pre]) pre++;
  let suf = 0;
  while (suf < a.length - pre && suf < b.length - pre && a[a.length - 1 - suf] === b[b.length - 1 - suf]) suf++;
  const am = a.length - suf;
  const bm = b.length - suf;
  const segs: Seg[] = [];
  const push = (op: Op, a0: number, a1: number, b0: number, b1: number) => {
    if (a1 === a0 && b1 === b0) return;
    const last = segs[segs.length - 1];
    if (last && last.op === op) {
      last.a[1] = a1;
      last.b[1] = b1;
    } else segs.push({ op, a: [a0, a1], b: [b0, b1] });
  };
  push('eq', 0, pre, 0, pre);
  const n = am - pre;
  const m = bm - pre;
  if (n * m > MAX_CELLS) {
    push('del', pre, am, pre, pre);
    push('ins', am, am, pre, bm);
  } else if (n === 0 || m === 0) {
    push('del', pre, am, pre, pre);
    push('ins', am, am, pre, bm);
  } else {
    // LCS table over the middle.
    const w = m + 1;
    const t = new Uint32Array((n + 1) * w);
    for (let i = n - 1; i >= 0; i--) {
      for (let j = m - 1; j >= 0; j--) {
        t[i * w + j] = a[pre + i] === b[pre + j] ? t[(i + 1) * w + j + 1]! + 1 : Math.max(t[(i + 1) * w + j]!, t[i * w + j + 1]!);
      }
    }
    let i = 0;
    let j = 0;
    while (i < n || j < m) {
      if (i < n && j < m && a[pre + i] === b[pre + j]) {
        push('eq', pre + i, pre + i + 1, pre + j, pre + j + 1);
        i++;
        j++;
      } else if (j < m && (i === n || t[i * w + j + 1]! > t[(i + 1) * w + j]!)) {
        push('ins', pre + i, pre + i, pre + j, pre + j + 1);
        j++;
      } else {
        push('del', pre + i, pre + i + 1, pre + j, pre + j);
        i++;
      }
    }
  }
  push('eq', am, a.length, bm, b.length);
  return segs;
}

export function wordDiff(oldText: string, newText: string): { old: string[]; new: string[]; segs: Seg[] } {
  const o = tokenize(oldText);
  const n = tokenize(newText);
  return { old: o, new: n, segs: diffTokens(o, n) };
}

/** Do the segments change anything other than whitespace? */
export function onlyWhitespace(d: { old: string[]; new: string[]; segs: Seg[] }): boolean {
  return d.segs.every((s) => s.op === 'eq' || (s.op === 'del' ? d.old.slice(s.a[0], s.a[1]) : d.new.slice(s.b[0], s.b[1])).every(isSpace));
}
