/** Aligning the blocks (and table rows) of an old and a new fragment. Pure. */

/** Index pairs of a longest common subsequence under `eq`. Falls back to common ends when the table would be huge. */
export function lcsPairs<A, B>(a: readonly A[], b: readonly B[], eq: (x: A, y: B) => boolean): [number, number][] {
  const pairs: [number, number][] = [];
  let pre = 0;
  while (pre < a.length && pre < b.length && eq(a[pre]!, b[pre]!)) pairs.push([pre, pre]), pre++;
  let suf = 0;
  const tail: [number, number][] = [];
  while (suf < a.length - pre && suf < b.length - pre && eq(a[a.length - 1 - suf]!, b[b.length - 1 - suf]!)) tail.push([a.length - 1 - suf, b.length - 1 - suf]), suf++;
  const n = a.length - pre - suf;
  const m = b.length - pre - suf;
  if (n > 0 && m > 0 && n * m <= 250_000) {
    const w = m + 1;
    const t = new Uint16Array((n + 1) * w);
    for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--) t[i * w + j] = eq(a[pre + i]!, b[pre + j]!) ? t[(i + 1) * w + j + 1]! + 1 : Math.max(t[(i + 1) * w + j]!, t[i * w + j + 1]!);
    let i = 0;
    let j = 0;
    while (i < n && j < m) {
      if (eq(a[pre + i]!, b[pre + j]!)) pairs.push([pre + i++, pre + j++]);
      else if (t[(i + 1) * w + j]! >= t[i * w + j + 1]!) i++;
      else j++;
    }
  }
  return pairs.concat(tail.reverse());
}

export type RowStatus = 'same' | 'ws' | 'added' | 'removed' | 'changed';

export interface AlignBlock {
  type: string;
  text: string;
  key: string;
}

export interface Row<B> {
  status: RowStatus;
  old?: B;
  new?: B;
}

const words = (s: string) => new Set(s.toLowerCase().match(/[\p{L}\p{N}_]+/gu) ?? []);

/** Jaccard similarity of the words of two texts, 0..1. */
export function similarity(x: string, y: string): number {
  const a = words(x);
  const b = words(y);
  if (a.size === 0 && b.size === 0) return x === y ? 1 : 0;
  let both = 0;
  for (const w of a) if (b.has(w)) both++;
  return both / (a.size + b.size - both);
}

const kindOf = (t: string) => (t === 'list' || t === 'blockquote' ? t : t);

/** Could these two blocks be the old and new versions of one block? */
export function related(o: AlignBlock, n: AlignBlock): boolean {
  return kindOf(o.type) === kindOf(n.type) && similarity(o.key, n.key) >= 0.3;
}

/**
 * Pairs the blocks of the old and new text, in order. Blocks with the same normalised text are the same block (marked
 * "whitespace only" when their source still differs). Between those, related blocks of one kind are a changed block;
 * a lone block of the same kind on each side is one too. Everything else is removed or added.
 */
export function alignBlocks<B extends AlignBlock>(oldB: readonly B[], newB: readonly B[]): Row<B>[] {
  const rows: Row<B>[] = [];
  const anchors = lcsPairs(oldB, newB, (x, y) => x.key === y.key);
  anchors.push([oldB.length, newB.length]);
  let i = 0;
  let j = 0;
  for (const [ai, bj] of anchors) {
    const oldGap = oldB.slice(i, ai);
    const newGap = newB.slice(j, bj);
    // The same kinds in the same order (one or several blocks) are edits of each other, whatever the words.
    const parallel = oldGap.length === newGap.length && oldGap.length > 0 && oldGap.every((o, k) => o.type === newGap[k]!.type);
    const inner: [number, number][] = parallel ? oldGap.map((_, k) => [k, k]) : lcsPairs(oldGap, newGap, related);
    let p = 0;
    let q = 0;
    for (const [pi, qj] of [...inner, [oldGap.length, newGap.length] as [number, number]]) {
      for (; p < pi; p++) rows.push({ status: 'removed', old: oldGap[p]! });
      for (; q < qj; q++) rows.push({ status: 'added', new: newGap[q]! });
      if (pi < oldGap.length && qj < newGap.length) {
        rows.push({ status: 'changed', old: oldGap[pi]!, new: newGap[qj]! });
        p++;
        q++;
      }
    }
    if (ai < oldB.length && bj < newB.length) {
      const o = oldB[ai]!;
      const n = newB[bj]!;
      rows.push({ status: o.text === n.text ? 'same' : 'ws', old: o, new: n });
    }
    i = ai + 1;
    j = bj + 1;
  }
  return rows;
}
