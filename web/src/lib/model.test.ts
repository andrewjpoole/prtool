import { describe, expect, it } from 'vitest';
import {
  applyMark,
  buildFileTree,
  buildModel,
  changeRank,
  groupOwnFiles,
  nextUnreviewed,
  percent,
  progressOf,
  resolveScope,
  rollback,
  shownPath,
} from './model';
import { bigStory, change, group, unit } from './testdata';

function small() {
  const units = [unit('u1', 'a/b/x.ts'), unit('u2', 'a/b/x.ts'), unit('u3', 'a/b/y.ts'), unit('u4', 'docs/r.md'), unit('u5', 'docs/z.md')];
  const changes = [
    change('c1', 'u1', 'significant'),
    change('c2', 'u1', 'trivial'),
    change('c3', 'u2', 'supporting'),
    change('c4', 'u3'),
    change('c5', 'u4', 'trivial'),
  ];
  const groups = [group('p', 0, ['c1', 'c2']), group('k', 0, ['c3', 'c1'], 'p'), group('q', 1, ['c5'])];
  return buildModel({ units, changes, groups });
}

describe('classes', () => {
  it('ranks no class as significant', () => {
    expect(changeRank({})).toBe(2);
    expect(changeRank({ class: 'trivial' })).toBe(0);
  });

  it('puts a unit in its most significant class', () => {
    const m = small();
    expect(m.classUnits[0]).toEqual(['u4']);
    expect(m.classUnits[1]).toEqual(['u2']);
    expect(m.classUnits[2]).toEqual(['u1', 'u3']);
    expect(m.unitRank.get('u5')).toBeNull();
  });
});

describe('scopes', () => {
  const m = small();
  it('resolves each scope', () => {
    expect(resolveScope(m, 'hunk', 'u2')).toEqual(['u2']);
    expect(resolveScope(m, 'hunk', 'nope')).toEqual([]);
    expect(resolveScope(m, 'file', 'file-a/b/x.ts')).toEqual(['u1', 'u2']);
    expect(resolveScope(m, 'class', 'trivial')).toEqual(['u4']);
    expect(resolveScope(m, 'all', 'all')).toHaveLength(5);
  });

  it('a group includes its child groups, de-duplicated', () => {
    expect(resolveScope(m, 'group', 'p').sort()).toEqual(['u1', 'u2']);
    expect(resolveScope(m, 'group', 'k').sort()).toEqual(['u1', 'u2']);
  });

  it('orders groups as a tree by `order`, children after parents', () => {
    expect(m.groupsInOrder.map((g) => [g.group.id, g.depth])).toEqual([['p', 0], ['k', 1], ['q', 0]]);
  });

  it('lists changes that are in no group', () => {
    expect(m.ungrouped.map((c) => c.id)).toEqual(['c4']);
  });

  it('survives a cycle and a missing parent', () => {
    const mm = buildModel({
      units: [unit('u1', 'a')],
      changes: [change('c1', 'u1')],
      groups: [group('a', 0, ['c1'], 'b'), group('b', 0, [], 'a'), group('c', 1, [], 'missing')],
    });
    expect(mm.groupsInOrder.map((g) => g.group.id).sort()).toEqual(['a', 'b', 'c']);
    expect(mm.roots.map((g) => g.group.id).sort()).toEqual(['a', 'c']);
  });
});

describe('progress maths', () => {
  it('counts and percentages', () => {
    const r = new Set(['u1', 'u2']);
    expect(progressOf(['u1', 'u2', 'u3'], r)).toEqual({ done: 2, total: 3, complete: false });
    expect(progressOf(['u1'], r).complete).toBe(true);
    expect(progressOf([], r).complete).toBe(false);
    expect(percent(1, 3)).toBe(33);
    expect(percent(0, 0)).toBe(0);
  });

  it('applies and rolls back only the ids it changed', () => {
    const before = new Set(['u1']);
    const optimistic = applyMark(before, ['u2', 'u3'], true);
    expect([...optimistic].sort()).toEqual(['u1', 'u2', 'u3']);
    const later = applyMark(optimistic, ['u4'], true);
    expect([...rollback(later, before, ['u2', 'u3'])].sort()).toEqual(['u1', 'u4']);
    expect([...applyMark(optimistic, ['u1'], false)].sort()).toEqual(['u2', 'u3']);
    expect(before.size).toBe(1);
  });

  it('finds the next unreviewed card, skipping other cards of the same unit', () => {
    const order = [
      { key: 'a', unitId: 'u1' },
      { key: 'b', unitId: 'u1' },
      { key: 'c', unitId: 'u2' },
      { key: 'd', unitId: 'u3' },
    ];
    expect(nextUnreviewed(order, 'a', new Set(['u2']))).toBe('d');
    expect(nextUnreviewed(order, 'd', new Set())).toBeNull();
    expect(nextUnreviewed(order, 'zz', new Set())).toBeNull();
  });
});

describe('file tree', () => {
  it('merges single-child chains and sorts directories before files', () => {
    const m = buildModel({
      units: [unit('1', 'a/b/c/x.ts'), unit('2', 'a/b/c/y.ts'), unit('3', 'a/b/d/z.ts'), unit('4', 'top.md')],
      changes: [],
      groups: [],
    });
    const tree = buildFileTree(m.files);
    expect(tree.dirs.map((d) => d.label)).toEqual(['a/b']);
    expect(tree.dirs[0]!.dirs.map((d) => d.label)).toEqual(['c', 'd']);
    expect(tree.files.map((f) => f.name)).toEqual(['top.md']);
    expect(tree.fileCount).toBe(4);
    expect(tree.unitIds).toHaveLength(4);
  });

  it('does not merge the root into its only directory', () => {
    const m = buildModel({ units: [unit('1', 'src/only/x.ts')], changes: [], groups: [] });
    const tree = buildFileTree(m.files);
    expect(tree.label).toBe('');
    expect(tree.dirs[0]!.label).toBe('src/only');
  });

  it('shows renames as old → new', () => {
    expect(shownPath(unit('1', 'n.md', { kind: 'rename', oldPath: 'o.md', newPath: 'n.md' }))).toBe('o.md → n.md');
  });
});

describe('a 400-unit story', () => {
  it('builds the model and resolves scopes quickly', () => {
    const story = bigStory(400);
    const t0 = performance.now();
    const m = buildModel(story);
    const reviewed = new Set<string>();
    for (let i = 0; i < 400; i++) {
      const ids = resolveScope(m, 'hunk', `u${i}`);
      for (const g of m.groupsInOrder) progressOf(g.unitIds, reviewed);
      applyMark(reviewed, ids, true);
    }
    buildFileTree(m.files);
    const ms = performance.now() - t0;
    expect(m.units).toHaveLength(400);
    expect(m.classUnits.flat()).toHaveLength(400);
    expect(ms).toBeLessThan(1000);
  });
});

describe('groupOwnFiles', () => {
  it('lists the files of a group\'s own changes with its units only, and the first change of each', () => {
    const units = [unit('u1', 'src/A.cs'), unit('u2', 'src/A.cs', { fileId: 'file-src/A.cs' }), unit('u3', 'src/B.cs'), unit('u4', 'src/C.cs')];
    const story = {
      units,
      changes: [change('c1', 'u1'), change('c2', 'u2'), change('c3', 'u3'), change('c4', 'u4')],
      groups: [group('g', 0, ['c1', 'c3', 'c2']), group('child', 1, ['c4'], 'g')],
    };
    const model = buildModel(story);
    const node = model.groupById.get('g')!;
    const { files, firstChange } = groupOwnFiles(model, node);
    expect(files.map((f) => f.path)).toEqual(['src/A.cs', 'src/B.cs']);
    expect(files[0]?.unitIds).toEqual(['u1', 'u2']);
    expect(firstChange.get('file-src/A.cs')).toBe('c1');
    // The original file info is not changed, and child group files are not included.
    expect(model.files.find((f) => f.path === 'src/A.cs')?.unitIds).toEqual(['u1', 'u2']);
    expect(files.some((f) => f.path === 'src/C.cs')).toBe(false);
  });
});
