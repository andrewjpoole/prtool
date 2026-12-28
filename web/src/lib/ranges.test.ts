import { describe, expect, it } from 'vitest';
import { applyOp, clickLine, countIn, countLines, covers, extendTo, fileKey, fullyCovers, linesLabel, neighbour, normalise, parseRangeFiles, selSpan, type CodeFile, type Selection } from './ranges';

const f: CodeFile = { path: 'a/b.cs', side: 'head', repo: null, sha: null };

describe('normalise', () => {
  it('sorts, merges overlapping and touching spans, and drops junk', () => {
    expect(normalise([[10, 12], [1, 3], [4, 5], [11, 20], [7, 7]])).toEqual([[1, 5], [7, 7], [10, 20]]);
    expect(normalise([[0, 3], [5, 4], [1.5, 2], [-1, 2]])).toEqual([]);
    expect(normalise([])).toEqual([]);
  });
});

describe('applyOp', () => {
  it('mark merges contiguous ranges for display', () => {
    expect(applyOp([[1, 3]], 'mark', 4, 6)).toEqual([[1, 6]]);
    expect(applyOp([[1, 3], [8, 9]], 'mark', 3, 8)).toEqual([[1, 9]]);
    expect(applyOp([[1, 3]], 'mark', 10, 12)).toEqual([[1, 3], [10, 12]]);
  });

  it('unmark of the middle splits, of an end trims, of everything removes', () => {
    expect(applyOp([[1, 10]], 'unmark', 4, 6)).toEqual([[1, 3], [7, 10]]);
    expect(applyOp([[1, 10]], 'unmark', 1, 3)).toEqual([[4, 10]]);
    expect(applyOp([[1, 10]], 'unmark', 8, 20)).toEqual([[1, 7]]);
    expect(applyOp([[1, 10]], 'unmark', 1, 10)).toEqual([]);
    expect(applyOp([[1, 3], [8, 9]], 'unmark', 2, 8)).toEqual([[1, 1], [9, 9]]);
  });

  it('is the same whichever way round the ends are given, and unmarking nothing changes nothing', () => {
    expect(applyOp([], 'mark', 9, 4)).toEqual([[4, 9]]);
    expect(applyOp([[1, 3]], 'unmark', 20, 30)).toEqual([[1, 3]]);
  });
});

describe('queries', () => {
  const spans = [[2, 4], [10, 10], [20, 25]] as const;
  it('covers finds single lines', () => {
    for (const n of [2, 3, 4, 10, 20, 25]) expect(covers(spans, n)).toBe(true);
    for (const n of [1, 5, 9, 11, 19, 26]) expect(covers(spans, n)).toBe(false);
    expect(covers([], 1)).toBe(false);
  });

  it('fullyCovers is true only when one span holds the whole selection', () => {
    expect(fullyCovers(spans, 2, 4)).toBe(true);
    expect(fullyCovers(spans, 21, 22)).toBe(true);
    expect(fullyCovers(spans, 3, 5)).toBe(false);
    expect(fullyCovers(spans, 4, 10)).toBe(false);
    expect(fullyCovers(spans, 4, 2)).toBe(true);
    expect(fullyCovers([], 1, 1)).toBe(false);
  });

  it('counts lines', () => {
    expect(countLines(spans)).toBe(3 + 1 + 6);
    expect(countIn(spans, 3, 21)).toBe(2 + 1 + 2);
    expect(countIn(spans, 30, 40)).toBe(0);
  });

  it('labels one line or a run, with an en dash', () => {
    expect(linesLabel(12, 12)).toBe('line 12');
    expect(linesLabel(12, 24)).toBe('lines 12–24');
    expect(linesLabel(24, 12)).toBe('lines 12–24');
  });
});

describe('selection', () => {
  it('a click selects one line; the same click again clears it; another line replaces it', () => {
    const a = clickLine(null, f, 'v', 5)!;
    expect(selSpan(a)).toEqual([5, 5]);
    expect(clickLine(a, f, 'v', 5)).toBeNull();
    const b = clickLine(a, f, 'v', 9)!;
    expect(selSpan(b)).toEqual([9, 9]);
  });

  it('shift extends from the anchor, either way, and keeps the anchor', () => {
    const a = clickLine(null, f, 'v', 10)!;
    const down = extendTo(a, f, 'v', 14);
    expect(selSpan(down)).toEqual([10, 14]);
    const up = extendTo(down, f, 'v', 7);
    expect(up.anchor).toBe(10);
    expect(selSpan(up)).toEqual([7, 10]);
  });

  it('shift in another view or file starts a new selection; with no selection it starts at the given line', () => {
    const a = clickLine(null, f, 'v1', 10)!;
    expect(selSpan(extendTo(a, f, 'v2', 14))).toEqual([14, 14]);
    expect(selSpan(extendTo(a, { ...f, side: 'base' }, 'v1', 14))).toEqual([14, 14]);
    expect(selSpan(extendTo(null, f, 'v', 14, 11))).toEqual([11, 14]);
  });

  it('neighbour moves along the numbers the view has and stops at the ends', () => {
    const nums = [1, 2, 5, 6];
    expect(neighbour(nums, 2, 1)).toBe(5);
    expect(neighbour(nums, 5, -1)).toBe(2);
    expect(neighbour(nums, 6, 1)).toBe(6);
    expect(neighbour(nums, 1, -1)).toBe(1);
    expect(neighbour(nums, 99, 1)).toBe(1);
  });

  it('the key tells sides, repos and shas apart and ignores case of repo and sha', () => {
    expect(fileKey(f)).not.toBe(fileKey({ ...f, side: 'base' }));
    expect(fileKey({ ...f, repo: 'O/R', sha: 'AB' })).toBe(fileKey({ ...f, repo: 'o/r', sha: 'ab' }));
    expect(fileKey(f)).not.toBe(fileKey({ ...f, repo: 'o/r', sha: 'ab' }));
    const s: Selection = { file: f, scope: 'v', anchor: 1, head: 2 };
    expect(selSpan(s)).toEqual([1, 2]);
  });
});

describe('parseRangeFiles', () => {
  it('reads well-formed entries and ignores the rest', () => {
    const out = parseRangeFiles([
      { path: 'a.cs', side: 'head', repo: null, sha: null, ranges: [[3, 4], [1, 2]] },
      { path: 'b.cs', side: 'sideways', ranges: [] },
      { path: 5, side: 'head', ranges: [] },
      { path: 'c.cs', side: 'head', repo: 'o/r', sha: 'ab', ranges: [[1, 1], 'x', [2]] },
      null,
    ]);
    expect(out).toEqual([
      { path: 'a.cs', side: 'head', repo: null, sha: null, ranges: [[1, 4]] },
      { path: 'c.cs', side: 'head', repo: 'o/r', sha: 'ab', ranges: [[1, 1]] },
    ]);
    expect(parseRangeFiles(undefined)).toEqual([]);
    expect(parseRangeFiles({})).toEqual([]);
  });
});
