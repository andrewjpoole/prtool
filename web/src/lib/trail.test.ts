import { describe, expect, it } from 'vitest';
import { anchorWindow, baseName, breadcrumb, clampWindow, depthOf, effectiveAnchor, fileTargetOf, findUnitForAnchor, rangeLabel, shortSha, stepKind, stopTarget, stepLabel, toursByGroup, tourVisits, upTarget } from './trail';
import type { StoryComment, Tour, TourStep } from './types';
import { unit } from './testdata';

const steps = (...depths: (number | undefined)[]): Pick<TourStep, 'depth'>[] => depths.map((d) => (d === undefined ? {} : { depth: d }));

describe('depth stack', () => {
  it('depth defaults to 0 and ignores nonsense', () => {
    expect(depthOf({})).toBe(0);
    expect(depthOf({ depth: 3 })).toBe(3);
    expect(depthOf({ depth: -1 })).toBe(0);
    expect(depthOf({ depth: 1.5 })).toBe(0);
    expect(depthOf({ depth: 99 })).toBe(32);
    expect(depthOf(undefined)).toBe(0);
  });

  // depth:      0  1  2  1  0  1  0
  const s = steps(0, 1, 2, 1, 0, 1, 0);

  it('Up is the previous stop with a smaller depth', () => {
    expect(upTarget(s, 0)).toBeNull();
    expect(upTarget(s, 1)).toBe(0);
    expect(upTarget(s, 2)).toBe(1);
    expect(upTarget(s, 3)).toBe(0);
    expect(upTarget(s, 4)).toBeNull();
    expect(upTarget(s, 5)).toBe(4);
    expect(upTarget(s, 6)).toBeNull();
  });

  it('Up is not the previous stop when that one is at the same depth', () => {
    expect(upTarget(steps(0, 1, 1, 1), 3)).toBe(0);
  });

  it('Up is disabled at the first stop and at any depth 0 stop', () => {
    expect(upTarget(steps(undefined, undefined), 1)).toBeNull();
  });

  it('is safe for bad indexes', () => {
    expect(upTarget(s, -1)).toBeNull();
    expect(upTarget(s, 99)).toBeNull();
    expect(upTarget(s, 1.5)).toBeNull();
    expect(upTarget([], 0)).toBeNull();
    expect(breadcrumb(s, 99)).toEqual([]);
  });

  it('breadcrumb runs from depth 0 down to the current stop', () => {
    expect(breadcrumb(s, 0)).toEqual([0]);
    expect(breadcrumb(s, 2)).toEqual([0, 1, 2]);
    expect(breadcrumb(s, 3)).toEqual([0, 3]);
    expect(breadcrumb(s, 5)).toEqual([4, 5]);
    expect(breadcrumb(s, 6)).toEqual([6]);
  });

  it('breadcrumb of a deep stop skips the siblings in between', () => {
    expect(breadcrumb(steps(0, 1, 2, 2, 3), 4)).toEqual([0, 1, 3, 4]);
  });

  it('each breadcrumb entry is strictly shallower than the next', () => {
    const deep = steps(0, 1, 2, 3, 2, 3, 4, 1, 2);
    for (let i = 0; i < deep.length; i++) {
      const chain = breadcrumb(deep, i);
      expect(chain[chain.length - 1]).toBe(i);
      for (let k = 1; k < chain.length; k++) expect(depthOf(deep[chain[k - 1] ?? 0])).toBeLessThan(depthOf(deep[chain[k] ?? 0]));
    }
  });
});

describe('anchorWindow', () => {
  it('adds 8 lines of context above and below', () => {
    expect(anchorWindow(20, 22)).toEqual({ from: 12, to: 30, hlFrom: 20, hlTo: 22 });
  });

  it('never starts before line 1', () => {
    expect(anchorWindow(3, 4)).toEqual({ from: 1, to: 12, hlFrom: 3, hlTo: 4 });
    expect(anchorWindow(1, 1).from).toBe(1);
  });

  it('a missing end is a single line; an inverted end is repaired', () => {
    expect(anchorWindow(10, undefined)).toEqual({ from: 2, to: 18, hlFrom: 10, hlTo: 10 });
    expect(anchorWindow(10, 4)).toEqual({ from: 2, to: 18, hlFrom: 10, hlTo: 10 });
  });

  it('no lines gives the top of the file with nothing highlighted', () => {
    expect(anchorWindow(undefined, undefined)).toEqual({ from: 1, to: 60, hlFrom: null, hlTo: null });
    expect(anchorWindow(0, 5).hlFrom).toBeNull();
    expect(anchorWindow(Number.NaN, 5).hlFrom).toBeNull();
    expect(anchorWindow(-3, 5).hlFrom).toBeNull();
  });

  it('clamps to the file length', () => {
    expect(clampWindow(anchorWindow(20, 22), 25)).toMatchObject({ from: 12, to: 25 });
    expect(clampWindow(anchorWindow(20, 22), 0)).toMatchObject({ to: 0, from: 1 });
  });

  it('labels ranges', () => {
    expect(rangeLabel({ startLine: 12, endLine: 14 })).toBe('L12-14');
    expect(rangeLabel({ startLine: 12, endLine: 12 })).toBe('L12');
    expect(rangeLabel({ startLine: 12 })).toBe('L12');
    expect(rangeLabel({})).toBe('');
  });
});

describe('steps and anchors', () => {
  const comments = new Map<string, StoryComment>([['c1', { id: 'c1', anchor: { path: 'src/A.cs', side: 'head', startLine: 3, endLine: 4 } }]]);

  it('classifies and labels', () => {
    expect(stepKind({ anchor: { path: 'a', side: 'head' } })).toBe('anchor');
    expect(stepKind({ commentId: 'c1' })).toBe('comment');
    expect(stepKind({ groupId: 'g' })).toBe('group');
    const groups = new Map([['g', { title: 'Group title' }]]);
    expect(stepLabel({ anchor: { path: 'src/dir/B.cs', side: 'head', startLine: 5, endLine: 9 } }, comments, groups)).toBe('B.cs L5-9');
    expect(stepLabel({ commentId: 'c1' }, comments, groups)).toBe('Comment on A.cs L3-4');
    expect(stepLabel({ commentId: 'zz' }, comments, groups)).toBe('Comment');
    expect(stepLabel({ groupId: 'g' }, comments, groups)).toBe('Group: Group title');
    expect(stepLabel({ groupId: 'unknown' }, comments, groups)).toBe('Group: unknown');
  });

  it('a comment step shows the code of the comment anchor', () => {
    expect(effectiveAnchor({ commentId: 'c1' }, comments)?.path).toBe('src/A.cs');
    expect(effectiveAnchor({ commentId: 'missing' }, comments)).toBeNull();
    expect(effectiveAnchor({ groupId: 'g' }, comments)).toBeNull();
  });

  it('file targets: head unless the anchor says base; a source forces head and lower-cases', () => {
    expect(fileTargetOf({ path: 'a', side: 'base' })).toEqual({ path: 'a', side: 'base' });
    expect(fileTargetOf({ path: 'a', side: 'head' })).toEqual({ path: 'a', side: 'head' });
    expect(fileTargetOf({ path: 'a', side: 'base', source: { owner: 'Org', repo: 'Lib', sha: 'ABCDEF' } })).toEqual({ path: 'a', side: 'head', repo: 'org/lib', sha: 'abcdef' });
  });

  it('small string helpers', () => {
    expect(baseName('a/b/c.cs')).toBe('c.cs');
    expect(baseName('c.cs')).toBe('c.cs');
    expect(shortSha('0123456789abcdef')).toBe('0123456');
  });
});

describe('tree grouping and seen counts', () => {
  const tour = (id: string, groupId?: string): Tour => ({ id, title: id, steps: [{ groupId: 'g' }], ...(groupId ? { groupId } : {}) });

  it('puts a trail under its group, else at the top, and keeps order', () => {
    const r = toursByGroup([tour('a', 'g1'), tour('b'), tour('c', 'g1'), tour('d', 'gone')], new Set(['g1', 'g2']));
    expect(r.byGroup.get('g1')?.map((t) => t.id)).toEqual(['a', 'c']);
    expect(r.top.map((t) => t.id)).toEqual(['b', 'd']);
  });

});

describe('findUnitForAnchor', () => {
  const a = unit('u1', 'src/A.cs', { new: { start: 10, count: 5 }, old: { start: 10, count: 4 } });
  const b = unit('u2', 'src/A.cs', { new: { start: 50, count: 3 }, old: { start: 48, count: 3 } });
  const r = unit('u3', 'src/New.cs', { kind: 'rename', oldPath: 'src/Old.cs', newPath: 'src/New.cs', path: 'src/New.cs' });
  const units = [a, b, r];

  it('picks the hunk that holds the first line', () => {
    expect(findUnitForAnchor(units, { path: 'src/A.cs', side: 'head', startLine: 51 })?.id).toBe('u2');
    expect(findUnitForAnchor(units, { path: 'src/A.cs', side: 'head', startLine: 12 })?.id).toBe('u1');
    expect(findUnitForAnchor(units, { path: 'src/A.cs', side: 'base', startLine: 49 })?.id).toBe('u2');
  });

  it('falls back to the first unit of the file, or null', () => {
    expect(findUnitForAnchor(units, { path: 'src/A.cs', side: 'head', startLine: 30 })?.id).toBe('u1');
    expect(findUnitForAnchor(units, { path: 'src/A.cs', side: 'head' })?.id).toBe('u1');
    expect(findUnitForAnchor(units, { path: 'src/Nope.cs', side: 'head', startLine: 1 })).toBeNull();
  });

  it('uses the old path on the base side of a rename', () => {
    expect(findUnitForAnchor(units, { path: 'src/Old.cs', side: 'base' })?.id).toBe('u3');
    expect(findUnitForAnchor(units, { path: 'src/New.cs', side: 'head' })?.id).toBe('u3');
  });

  it('never matches a file in another repository', () => {
    expect(findUnitForAnchor(units, { path: 'src/A.cs', side: 'head', startLine: 12, source: { owner: 'o', repo: 'r', sha: 'a'.repeat(40) } })).toBeNull();
  });
});

describe('stopTarget', () => {
  const hunk = unit('h1', 'src/A.cs', { new: { start: 10, count: 5 }, old: { start: 10, count: 4 } });
  const fileUnit = unit('f1', 'src/B.cs', { unit: 'file' });
  const units = [hunk, fileUnit];
  const all = () => true;
  const none = new Map<string, StoryComment>();

  it('an anchor inside a hunk with a card is a diff stop', () => {
    const t = stopTarget({ anchor: { path: 'src/A.cs', side: 'head', startLine: 12, endLine: 13 } }, none, units, all);
    expect(t.kind).toBe('diff');
  });

  it('outside the hunk, in a file-level unit, in another repository, without lines or without a card is a file stop', () => {
    expect(stopTarget({ anchor: { path: 'src/A.cs', side: 'head', startLine: 40 } }, none, units, all).kind).toBe('file');
    expect(stopTarget({ anchor: { path: 'src/B.cs', side: 'head', startLine: 1 } }, none, units, all).kind).toBe('file');
    expect(stopTarget({ anchor: { path: 'src/A.cs', side: 'head', startLine: 12, source: { owner: 'o', repo: 'r', sha: 'a'.repeat(40) } } }, none, units, all).kind).toBe('file');
    expect(stopTarget({ anchor: { path: 'src/A.cs', side: 'head' } }, none, units, all).kind).toBe('file');
    expect(stopTarget({ anchor: { path: 'src/A.cs', side: 'head', startLine: 12 } }, none, units, () => false).kind).toBe('file');
  });

  it('a base-side anchor uses the old range', () => {
    expect(stopTarget({ anchor: { path: 'src/A.cs', side: 'base', startLine: 13 } }, none, units, all).kind).toBe('diff');
    expect(stopTarget({ anchor: { path: 'src/A.cs', side: 'base', startLine: 14 } }, none, units, all).kind).toBe('file');
  });

  it('group, comment with and without an anchor', () => {
    expect(stopTarget({ groupId: 'g' }, none, units, all)).toEqual({ kind: 'group', groupId: 'g' });
    expect(stopTarget({ commentId: 'c' }, none, units, all).kind).toBe('none');
    const withAnchor = new Map<string, StoryComment>([['c', { id: 'c', anchor: { path: 'src/A.cs', side: 'head', startLine: 11 } }]]);
    expect(stopTarget({ commentId: 'c' }, withAnchor, units, all).kind).toBe('diff');
  });
});

describe('tourVisits', () => {
  it('collects files of this repository and groups, not other repositories', () => {
    const tour: Tour = {
      id: 't',
      title: 't',
      groupId: 'g0',
      origin: { path: 'src/O.cs', side: 'head', startLine: 1 },
      steps: [
        { anchor: { path: 'src/A.cs', side: 'head' } },
        { anchor: { path: 'lib/X.cs', side: 'head', source: { owner: 'o', repo: 'r', sha: 'a'.repeat(40) } } },
        { groupId: 'g1' },
        { commentId: 'c' },
      ],
    };
    const v = tourVisits(tour);
    expect([...v.paths].sort()).toEqual(['src/A.cs', 'src/O.cs']);
    expect([...v.groups].sort()).toEqual(['g0', 'g1']);
  });
});
