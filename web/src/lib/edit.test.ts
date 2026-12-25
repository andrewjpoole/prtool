import { describe, expect, it } from 'vitest';
import {
  checkNewId, createGroup, deleteGroup, describeOp, draftReducer, mergeGroups, moveChanges, parseTags, reclassify, renameGroup, reorder,
  requestBody, savedQuery, readSaved, siblingsOf, splitGroup, splitPrecondition, changedFromBase, updateChange, isStoryFileName, TITLE_MAX, TEXT_MAX, type EditOp,
} from './edit';
import { buildModel } from './model';
import { change, group, unit } from './testdata';

const units = [unit('u1', 'a.cs'), unit('u2', 'b.cs'), unit('u3', 'c.cs'), unit('u4', 'd.cs')];
const changes = [change('c1', 'u1', 'significant'), change('c2', 'u2'), change('c3', 'u3', 'trivial'), change('c4', 'u4', 'trivial')];
const groups = [
  { ...group('p', 0, ['c1']), title: 'Parent', rationale: 'why' },
  { ...group('k', 0, ['c2', 'c3'], 'p'), title: 'Kid' },
  { ...group('k2', 1, ['c4'], 'p'), title: 'Kid two' },
  { ...group('q', 1, ['c4' + 'x']), title: 'Other' },
];
const model = buildModel({ units, changes, groups });
const ok = (b: ReturnType<typeof createGroup>) => (b.ok ? b.op : (() => { throw new Error(b.error); })());

describe('builders produce the exact server shapes', () => {
  it('createGroup', () => {
    expect(ok(createGroup(model, { title: ' New ', changeIds: ['c1'] }))).toEqual({ op: 'createGroup', title: 'New', changeIds: ['c1'] });
    expect(ok(createGroup(model, { title: 'N', changeIds: ['c1'], parentId: 'p', rationale: 'r' }))).toEqual({ op: 'createGroup', title: 'N', changeIds: ['c1'], parentId: 'p', rationale: 'r' });
  });

  it('createGroup refuses bad input', () => {
    expect(createGroup(model, { title: '  ', changeIds: ['c1'] }).ok).toBe(false);
    expect(createGroup(model, { title: 'x'.repeat(TITLE_MAX + 1), changeIds: ['c1'] }).ok).toBe(false);
    expect(createGroup(model, { title: 'x'.repeat(TITLE_MAX), changeIds: ['c1'] }).ok).toBe(true);
    expect(createGroup(model, { title: 'x', changeIds: [] }).ok).toBe(false);
    expect(createGroup(model, { title: 'x', changeIds: ['nope'] }).ok).toBe(false);
    expect(createGroup(model, { title: 'x', changeIds: ['c1'], parentId: 'nope' }).ok).toBe(false);
    expect(createGroup(model, { title: 'x', changeIds: ['c1'], rationale: 'r'.repeat(TEXT_MAX + 1) }).ok).toBe(false);
  });

  it('renameGroup sends only what changed and null to clear', () => {
    expect(ok(renameGroup(model, 'p', { title: 'Renamed', rationale: 'why' }))).toEqual({ op: 'updateGroup', id: 'p', title: 'Renamed' });
    expect(ok(renameGroup(model, 'p', { title: 'Parent', rationale: '' }))).toEqual({ op: 'updateGroup', id: 'p', rationale: null });
    expect(ok(renameGroup(model, 'p', { title: 'Parent', rationale: 'new' }))).toEqual({ op: 'updateGroup', id: 'p', rationale: 'new' });
    expect(renameGroup(model, 'p', { title: 'Parent', rationale: 'why' }).ok).toBe(false);
    expect(renameGroup(model, 'p', { title: '', rationale: 'why' }).ok).toBe(false);
    expect(renameGroup(model, 'zz', { title: 'x', rationale: '' }).ok).toBe(false);
  });

  it('moveChanges, mergeGroups, deleteGroup, reclassify', () => {
    expect(ok(moveChanges(model, ['c1', 'c2'], 'q'))).toEqual({ op: 'moveChanges', changeIds: ['c1', 'c2'], to: 'q' });
    expect(ok(moveChanges(model, ['c1'], null))).toEqual({ op: 'moveChanges', changeIds: ['c1'] });
    expect(moveChanges(model, [], 'q').ok).toBe(false);
    expect(moveChanges(model, ['c1'], 'nope').ok).toBe(false);
    expect(ok(mergeGroups(model, 'k', 'k2'))).toEqual({ op: 'mergeGroups', from: ['k'], into: 'k2' });
    expect(mergeGroups(model, 'k', 'k').ok).toBe(false);
    expect(ok(deleteGroup(model, 'k', null))).toEqual({ op: 'deleteGroup', id: 'k' });
    expect(ok(deleteGroup(model, 'k', 'k2'))).toEqual({ op: 'deleteGroup', id: 'k', into: 'k2' });
    expect(deleteGroup(model, 'k', 'k').ok).toBe(false);
    expect(ok(reclassify(model, ['c1'], 'trivial'))).toEqual({ op: 'reclassify', changeIds: ['c1'], class: 'trivial' });
    expect(reclassify(model, ['c1'], 'huge').ok).toBe(false);
  });

  it('updateChange validates tags and reason and sends only changes', () => {
    expect(ok(updateChange(model, 'c1', { reason: 'new reason', tags: 'docs, x-my-tag' }))).toEqual({ op: 'updateChange', id: 'c1', reason: 'new reason', tags: ['docs', 'x-my-tag'] });
    expect(updateChange(model, 'c1', { reason: '', tags: '' }).ok).toBe(false);
    const withReason = buildModel({ units, changes: [{ ...change('c1', 'u1'), reason: 'r', tags: ['docs'] }], groups: [group('p', 0, ['c1'])] });
    expect(ok(updateChange(withReason, 'c1', { reason: '  ', tags: '' }))).toEqual({ op: 'updateChange', id: 'c1', reason: null, tags: [] });
    expect(ok(updateChange(withReason, 'c1', { reason: 'r', tags: 'docs config' }))).toEqual({ op: 'updateChange', id: 'c1', tags: ['docs', 'config'] });
    expect(updateChange(model, 'c1', { reason: 'x'.repeat(TEXT_MAX + 1), tags: '' }).ok).toBe(false);
    expect(updateChange(model, 'c1', { reason: '', tags: 'bogus' }).ok).toBe(false);
  });
});

describe('tags and ids', () => {
  it('accepts schema tags and x-kebab only', () => {
    expect(parseTags('rename docs  x-a-b,config')).toEqual({ ok: true, tags: ['rename', 'docs', 'x-a-b', 'config'] });
    for (const bad of ['unknown', 'x-', 'x-A', 'x--a', 'X-a', 'docs docs', 'x-a_b']) expect(parseTags(bad).ok, bad).toBe(false);
    expect(parseTags('').ok).toBe(true);
  });

  it('new ids follow the pattern', () => {
    expect(checkNewId('')).toBeNull();
    expect(checkNewId('g-1_a')).toBeNull();
    for (const bad of ['1a', '-a', 'a b', 'a'.repeat(65), 'a.b']) expect(checkNewId(bad), bad).not.toBeNull();
    expect(checkNewId('a'.repeat(64))).toBeNull();
  });

  it('story file names', () => {
    expect(isStoryFileName('story.edit-1.json')).toBe(true);
    for (const bad of ['../x.json', 'a/b.json', 'x', '', 5, null, 'x.json?y']) expect(isStoryFileName(bad)).toBe(false);
  });
});

describe('reorder and split', () => {
  it('computes the full sibling list from the loaded order, with the parent', () => {
    expect(siblingsOf(model, 'k')).toEqual({ parentId: 'p', ids: ['k', 'k2'] });
    expect(siblingsOf(model, 'q')).toEqual({ parentId: undefined, ids: ['p', 'q'] });
    expect(ok(reorder(model, 'k', 1))).toEqual({ op: 'reorderGroups', ids: ['k2', 'k'], parentId: 'p' });
    expect(ok(reorder(model, 'q', -1))).toEqual({ op: 'reorderGroups', ids: ['q', 'p'] });
  });

  it('refuses the edges of the sibling list', () => {
    expect(reorder(model, 'k', -1).ok).toBe(false);
    expect(reorder(model, 'k2', 1).ok).toBe(false);
  });

  it('split needs direct members of one group and must not empty it', () => {
    expect(splitPrecondition(model, ['c3'])).toEqual({ ok: true, groupId: 'k' });
    expect(splitPrecondition(model, ['c2', 'c3']).ok).toBe(false);
    expect(splitPrecondition(model, ['c2', 'c4']).ok).toBe(false);
    expect(splitPrecondition(model, []).ok).toBe(false);
    expect(ok(splitGroup(model, ['c3'], 'Rest'))).toEqual({ op: 'splitGroup', id: 'k', title: 'Rest', changeIds: ['c3'] });
    expect(splitGroup(model, ['c3'], '').ok).toBe(false);
    // a group with children may give away all of its direct changes
    expect(splitPrecondition(model, ['c1']).ok).toBe(true);
  });
});

describe('draft', () => {
  const a: EditOp = { op: 'deleteGroup', id: 'k' };
  const b: EditOp = { op: 'reclassify', changeIds: ['c1'], class: 'trivial' };
  it('adds, undoes and discards without mutating', () => {
    const s0: EditOp[] = [];
    const s1 = draftReducer(s0, { type: 'add', op: a });
    const s2 = draftReducer(s1, { type: 'add', op: b });
    expect(s2).toEqual([a, b]);
    expect(s0).toEqual([]);
    expect(draftReducer(s2, { type: 'undo' })).toEqual([a]);
    expect(draftReducer([], { type: 'undo' })).toEqual([]);
    expect(draftReducer(s2, { type: 'discard' })).toEqual([]);
  });

  it('caps the draft at 500 ops', () => {
    let s: EditOp[] = [];
    for (let i = 0; i < 510; i++) s = draftReducer(s, { type: 'add', op: a });
    expect(s).toHaveLength(500);
  });

  it('the request body has exactly the ops key', () => {
    expect(JSON.parse(requestBody([a]))).toEqual({ ops: [a] });
    expect(Object.keys(JSON.parse(requestBody([])))).toEqual(['ops']);
  });

  it('finds changes that differ from the base story', () => {
    const moved = buildModel({
      units,
      changes: [{ ...changes[0]!, class: 'trivial' as const }, changes[1]!, { ...changes[2]!, reason: 'now' }, changes[3]!],
      groups: [group('p', 0, ['c1']), { ...group('k', 0, ['c2'], 'p'), title: 'Kid' }, { ...group('k2', 1, ['c4', 'c3'], 'p'), title: 'Kid two' }, groups[3]!],
    });
    expect([...changedFromBase(model, moved)].sort()).toEqual(['c1', 'c3']);
    expect(changedFromBase(model, model).size).toBe(0);
  });
});

describe('readable lines', () => {
  it('uses titles', () => {
    expect(describeOp({ op: 'mergeGroups', from: ['k'], into: 'k2' }, model)).toBe('Merge "Kid" into "Kid two"');
    expect(describeOp({ op: 'moveChanges', changeIds: ['c1'], to: 'q' }, model)).toBe('Move the change in a.cs to "Other"');
    expect(describeOp({ op: 'moveChanges', changeIds: ['c1', 'c2'] }, model)).toBe('Move 2 changes to Ungrouped');
    expect(describeOp({ op: 'deleteGroup', id: 'k', into: 'q' }, model)).toContain('into "Other"');
    expect(describeOp({ op: 'reclassify', changeIds: ['c1', 'c2', 'c3'], class: 'trivial' }, model)).toBe('Reclassify 3 changes as trivial');
    expect(describeOp({ op: 'updateGroup', id: 'p', title: 'T' }, model)).toBe('Update "Parent": rename to "T"');
    expect(describeOp({ op: 'reorderGroups', ids: ['q', 'p'] }, model)).toContain('"Other", "Parent"');
    expect(describeOp({ op: 'splitGroup', id: 'k', title: 'Rest', changeIds: ['c3'] }, model)).toContain('new group "Rest"');
    expect(describeOp({ op: 'createGroup', title: 'N', changeIds: ['c1', 'c2'], parentId: 'p' }, model)).toBe('Create group "N" under "Parent" from 2 changes');
  });

  it('falls back to ids for unknown references and never throws', () => {
    expect(describeOp({ op: 'mergeGroups', from: ['zz'], into: 'yy' }, model)).toBe('Merge "zz" into "yy"');
  });
});

describe('saved notice', () => {
  it('reads and builds the saved query', () => {
    expect(readSaved('?saved=1')).toBe(true);
    expect(readSaved('?view=files&saved=1')).toBe(true);
    expect(readSaved('?saved=0')).toBe(false);
    expect(readSaved('')).toBe(false);
    expect(savedQuery('story', false)).toBe('?saved=1');
    expect(savedQuery('files', true)).toBe('?view=files&hide=1&saved=1');
  });
});
