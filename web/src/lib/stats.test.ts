import { describe, expect, it } from 'vitest';
import { buildModel } from './model';
import { classOfUnit, computeStats, dirOf, parseStatDepth, percentLabels, sortRows } from './stats';
import type { Change, ChangeClass, Unit } from './types';

let n = 0;
const hunk = (path: string, added: number, removed: number, over: Partial<Unit> = {}): Unit => ({
  id: `h${++n}`, unit: 'hunk', fileId: over.fileId ?? `f:${path}`, path, oldPath: path, newPath: path, kind: 'modify', old: null, new: null, added, removed, text: '', ...over,
});
const ch = (u: Unit, cls?: ChangeClass): Change => ({ id: `c${u.id}`, hunkRef: u.id, kind: 'modify', tags: [], ...(cls ? { class: cls } : {}) });
const stats = (units: Unit[], changes: Change[], depth = 1) => {
  const m = buildModel({ units, groups: [], changes });
  return computeStats(units, m.changesByUnit, depth);
};
const row = (s: ReturnType<typeof stats>, dir: string) => s.rows.find((r) => r.dir === dir)!;

describe('directories', () => {
  it('cuts at the depth; root files are (root)', () => {
    expect(dirOf('README.md', 1)).toBe('(root)');
    expect(dirOf('src/a.cs', 1)).toBe('src');
    expect(dirOf('src/A/B/c.cs', 1)).toBe('src');
    expect(dirOf('src/A/B/c.cs', 2)).toBe('src/A');
    expect(dirOf('src/A/B/c.cs', 3)).toBe('src/A/B');
    expect(dirOf('src/A/B/c.cs', 9)).toBe('src/A/B');
    expect(dirOf('src/a.cs', 3)).toBe('src');
    expect(dirOf('.squad/team.md', 1)).toBe('.squad');
  });
  it('depth setting parses safely', () => {
    expect([null, '', 'x', '0', '4', '2', '3'].map(parseStatDepth)).toEqual([1, 1, 1, 1, 1, 2, 3]);
  });
});

describe('attribution', () => {
  const a = hunk('src/A/x.cs', 3, 1);
  const b = hunk('src/B/y.cs', 10, 0);
  const c = hunk('tests/t.cs', 2, 2);
  const d = hunk('docs/g.md', 0, 5);
  const e = hunk('README.md', 1, 1);
  const units = [a, b, c, d, e];
  const changes = [ch(a, 'significant'), ch(b, 'supporting'), ch(c, 'trivial'), ch(d, 'trivial'), ch(e, 'supporting')];

  it('adds added and removed lines to the class of the covering change', () => {
    const s = stats(units, changes);
    expect(row(s, 'src').lines).toEqual({ significant: 4, supporting: 10, trivial: 0 });
    expect(row(s, 'tests').lines).toEqual({ significant: 0, supporting: 0, trivial: 4 });
    expect(row(s, 'docs').total).toBe(5);
    expect(row(s, '(root)').lines.supporting).toBe(2);
    expect(s.totalRow.total).toBe(4 + 10 + 4 + 5 + 2);
    expect(s.totalRow.files).toBe(5);
    expect(s.hasUnclassed).toBe(false);
  });
  it('columns add up to the total row', () => {
    const s = stats(units, changes);
    for (const k of ['significant', 'supporting', 'trivial'] as const) expect(s.rows.reduce((x, r) => x + r.lines[k], 0)).toBe(s.totalRow.lines[k]);
    expect(s.rows.reduce((x, r) => x + r.total, 0)).toBe(s.totalRow.total);
  });
  it('depth 2 and 3 split a directory; files directly in it stay in it', () => {
    const extra = hunk('src/top.cs', 1, 0);
    const s2 = stats([...units, extra], [...changes, ch(extra, 'trivial')], 2);
    expect(s2.rows.map((r) => r.dir).sort()).toEqual(['(root)', 'docs', 'src', 'src/A', 'src/B', 'tests']);
    expect(row(s2, 'src').total).toBe(1);
    expect(row(s2, 'src/A').total).toBe(4);
    const deep = hunk('src/A/B/C/z.cs', 1, 1);
    const s3 = stats([a, deep], [ch(a, 'significant'), ch(deep, 'significant')], 3);
    expect(s3.rows.map((r) => r.dir).sort()).toEqual(['src/A', 'src/A/B']);
  });
  it('the most significant class wins when two changes cover one hunk', () => {
    expect(classOfUnit([{ class: 'trivial' }, { class: 'significant' }])).toBe('significant');
    expect(classOfUnit([{}, { class: 'supporting' }])).toBe('supporting');
    expect(classOfUnit([{}])).toBeNull();
    expect(classOfUnit(undefined)).toBeNull();
  });
});

describe('files', () => {
  it('counts a file once however many hunks it has', () => {
    const h1 = hunk('src/a.cs', 1, 0, { fileId: 'f1' });
    const h2 = hunk('src/a.cs', 2, 0, { fileId: 'f1' });
    const s = stats([h1, h2], [ch(h1, 'significant'), ch(h2, 'significant')]);
    expect(row(s, 'src')).toMatchObject({ files: 1, total: 3 });
  });
  it('a rename counts once, under its new path, and its lines are only the hunks', () => {
    const r: Unit = { ...hunk('lib/new.cs', 0, 0), unit: 'file', kind: 'rename', oldPath: 'src/old.cs', newPath: 'lib/new.cs', fileId: 'fr' };
    const s = stats([r], []);
    expect(s.rows.map((x) => x.dir)).toEqual(['lib']);
    expect(row(s, 'lib')).toMatchObject({ files: 1, total: 0 });
  });
  it('a binary or mode-only file counts toward Files only, even with line numbers on the unit', () => {
    const bin: Unit = { ...hunk('assets/logo.png', 99, 99), unit: 'file', fileId: 'fb' };
    const s = stats([bin], []);
    expect(row(s, 'assets')).toMatchObject({ files: 1, total: 0, unclassed: 0 });
    expect(s.totalRow.total).toBe(0);
  });
  it('a deleted file is counted under its old path', () => {
    const d: Unit = { ...hunk('old/x.md', 0, 7), kind: 'delete', newPath: null };
    const s = stats([d], [ch(d, 'trivial')]);
    expect(row(s, 'old').lines.trivial).toBe(7);
  });
});

describe('unclassed, empty and percentages', () => {
  it('lines with no classed change are Unclassed, and only then is the column wanted', () => {
    const a = hunk('src/a.cs', 2, 0);
    const b = hunk('src/b.cs', 3, 0);
    const s = stats([a, b], [ch(a, 'significant'), ch(b)]);
    expect(s.hasUnclassed).toBe(true);
    expect(row(s, 'src')).toMatchObject({ unclassed: 3, total: 5 });
    expect(stats([a], []).totalRow.unclassed).toBe(2);
  });
  it('an empty PR has no rows and a zero total', () => {
    const s = stats([], []);
    expect(s.rows).toEqual([]);
    expect(s.totalRow).toMatchObject({ total: 0, files: 0, pct: '0%' });
  });
  it('a PR with no significant lines (docs only) has zero in that column', () => {
    const a = hunk('docs/a.md', 4, 0);
    const s = stats([a], [ch(a, 'trivial')]);
    expect(s.totalRow.lines.significant).toBe(0);
    expect(row(s, 'docs').pct).toBe('100%');
  });
  it('percentages add up to 100 (largest remainder) and tiny shares read <1%', () => {
    expect(percentLabels([100 / 3, 100 / 3, 100 / 3])).toEqual(['34%', '33%', '33%']);
    expect(percentLabels([50, 50])).toEqual(['50%', '50%']);
    expect(percentLabels([99.6, 0.4])).toEqual(['100%', '<1%']);
    expect(percentLabels([0, 100])).toEqual(['0%', '100%']);
    expect(percentLabels([0, 0])).toEqual(['0%', '0%']);
    const shares = [12.5, 12.5, 12.5, 12.5, 12.5, 12.5, 12.5, 12.5];
    expect(percentLabels(shares).reduce((a, p) => a + parseInt(p), 0)).toBe(100);
  });
  it('sorts by total descending by default order, ties by name; other keys and directions work', () => {
    const a = hunk('b/x', 5, 0);
    const b = hunk('a/x', 5, 0);
    const c = hunk('c/x', 9, 0);
    const s = stats([a, b, c], [ch(a, 'trivial'), ch(b, 'trivial'), ch(c, 'significant')]);
    expect(sortRows(s.rows, 'total', 'desc').map((r) => r.dir)).toEqual(['c', 'a', 'b']);
    expect(sortRows(s.rows, 'dir', 'asc').map((r) => r.dir)).toEqual(['a', 'b', 'c']);
    expect(sortRows(s.rows, 'trivial', 'desc').map((r) => r.dir)).toEqual(['a', 'b', 'c']);
    expect(sortRows(s.rows, 'significant', 'desc')[0]!.dir).toBe('c');
  });
});
