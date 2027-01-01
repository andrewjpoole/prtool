import { describe, expect, it } from 'vitest';
import { diffSpans, docSpans } from './md/build';
import { assignThreads, shiftSpans } from './mdComments';
import type { Thread } from './comments';

const th = (id: string, side: 'LEFT' | 'RIGHT', line: number | null, outdated = false): Thread => ({ id, resolved: false, outdated, path: 'a.md', side, line, startLine: null, startSide: null, originalLine: line, canResolve: true, canUnresolve: false, comments: [] });

describe('docSpans', () => {
  it('gives each rendered block its 1-based line span', () => {
    expect(docSpans('# Title\n\nSome *text*\nmore\n\n- a\n- b\n\n```js\nx\n```\n')).toEqual([[1, 1], [3, 4], [6, 7], [9, 11]]);
  });
});

describe('assignThreads', () => {
  const rows = [
    { old: null, new: [1, 1] as [number, number] },
    { old: [3, 4] as [number, number], new: [3, 5] as [number, number] },
    { old: [6, 6] as [number, number], new: null },
  ];
  it('puts a thread under the block that holds its end line, on its own side', () => {
    const r = assignThreads(rows, [th('a', 'RIGHT', 1), th('b', 'RIGHT', 5), th('c', 'LEFT', 4), th('d', 'LEFT', 6)]);
    expect([...r.byRow].map(([i, l]) => [i, l.map((t) => t.id)])).toEqual([[0, ['a']], [1, ['b', 'c']], [2, ['d']]]);
    expect(r.unmapped).toEqual([]);
  });
  it('a block that exists only on the old side takes no new-side thread', () => {
    expect(assignThreads(rows, [th('x', 'RIGHT', 6)]).unmapped.map((t) => t.id)).toEqual(['x']);
  });
  it('outdated threads and lines no block covers are unmapped', () => {
    const r = assignThreads(rows, [th('o', 'RIGHT', null, true), th('gap', 'RIGHT', 2), th('far', 'RIGHT', 99)]);
    expect(r.byRow.size).toBe(0);
    expect(r.unmapped.map((t) => t.id)).toEqual(['o', 'gap', 'far']);
  });
});

describe('rows of a rendered change', () => {
  it('gives the rows of a diff their spans, which shift to file lines', () => {
    const spans = diffSpans('# A\n\nold para\n\nkeep', '# A\n\nnew para\n\nkeep\n\nadded');
    expect(spans.length).toBe(4);
    expect(spans[0]).toEqual({ old: [1, 1], new: [1, 1] });
    expect(spans[3]).toEqual({ old: null, new: [7, 7] });
    expect(shiftSpans(spans, 40, 50)[3]).toEqual({ old: null, new: [56, 56] });
  });
});
