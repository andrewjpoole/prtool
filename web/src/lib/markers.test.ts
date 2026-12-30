import { describe, expect, it } from 'vitest';
import { buildMarkers, holesLabel, markersAt, toursInFile, viewKey, viewKeyOfFile } from './markers';
import type { StoryComment, Tour } from './types';

const a = (path: string, startLine?: number, extra: object = {}) => ({ path, side: 'head', ...(startLine ? { startLine } : {}), ...extra });
const tours: Tour[] = [
  { id: 't1', title: 'One', steps: [{ anchor: a('x.cs', 5) }, { anchor: a('y.cs', 9, { side: 'base' }) }, { groupId: 'g' }] },
  { id: 't2', title: 'Two', steps: [{ anchor: a('x.cs', 5) }, { anchor: a('x.cs', 7) }, { anchor: a('k.cs', 3, { source: { owner: 'Org', repo: 'Kit', sha: 'AB' } }) }, { commentId: 'c1' }] },
] as unknown as Tour[];
const comments = new Map<string, StoryComment>([['c1', { id: 'c1', anchor: a('z.cs', 2) } as unknown as StoryComment]]);

describe('buildMarkers', () => {
  const idx = buildMarkers(tours, comments);

  it('puts a stop on the first line of its anchor, per file and side', () => {
    expect(markersAt(idx, viewKey('head', null, null, 'x.cs'), 7)?.map((s) => [s.tourId, s.step])).toEqual([['t2', 1]]);
    expect(markersAt(idx, viewKey('base', null, null, 'y.cs'), 9)?.map((s) => s.tourId)).toEqual(['t1']);
    // The other side of the same file has none.
    expect(markersAt(idx, viewKey('head', null, null, 'y.cs'), 9)).toBeUndefined();
    expect(markersAt(idx, viewKey('head', null, null, 'x.cs'), 6)).toBeUndefined();
    expect(markersAt(idx, viewKey('head', null, null, 'x.cs'), null)).toBeUndefined();
  });

  it('groups several trails that start at the same line', () => {
    const here = markersAt(idx, viewKey('head', null, null, 'x.cs'), 5)!;
    expect(here.map((s) => `${s.tourId}/${s.step}`)).toEqual(['t1/0', 't2/0']);
    expect(here.map((s) => s.tourTitle)).toEqual(['One', 'Two']);
  });

  it('keys another repository by repo and commit, ignoring case; comment anchors count; group stops do not', () => {
    expect(markersAt(idx, viewKey('head', 'org/kit', 'ab', 'k.cs'), 3)?.[0]?.tourId).toBe('t2');
    expect(markersAt(idx, viewKey('head', null, null, 'k.cs'), 3)).toBeUndefined();
    expect(markersAt(idx, viewKey('head', null, null, 'z.cs'), 2)?.[0]?.step).toBe(3);
  });

  it('lists the trails per file once each, in story order', () => {
    expect(toursInFile(idx, 'x.cs').map((t) => t.id)).toEqual(['t1', 't2']);
    expect(toursInFile(idx, 'y.cs').map((t) => t.id)).toEqual(['t1']);
    expect(toursInFile(idx, 'nope.cs')).toEqual([]);
    // The same path in another repository is another file.
    expect(toursInFile(idx, 'k.cs').map((t) => t.id)).toEqual([]);
    expect(toursInFile(idx, 'k.cs', 'ORG/kit').map((t) => t.id)).toEqual(['t2']);
    expect(toursInFile(idx, undefined)).toEqual([]);
  });

  it('a step with no line still makes the file count, with no line marker', () => {
    const i = buildMarkers([{ id: 't', title: 'T', steps: [{ anchor: a('w.cs') }] } as unknown as Tour], new Map());
    expect(toursInFile(i, 'w.cs')).toHaveLength(1);
    expect(i.lines.size).toBe(0);
  });
});

describe('viewKeyOfFile', () => {
  it('folds the PR repo into the empty repo and keeps other repositories apart', () => {
    const f = { path: 'a.cs', side: 'head' as const };
    expect(viewKeyOfFile({ ...f, repo: 'o/r', sha: 'ff' }, 'O/R')).toBe(viewKey('head', null, null, 'a.cs'));
    expect(viewKeyOfFile({ ...f, repo: null, sha: null }, 'o/r')).toBe(viewKey('head', null, null, 'a.cs'));
    expect(viewKeyOfFile({ ...f, repo: 'x/y', sha: 'AB' }, 'o/r')).toBe(viewKey('head', 'x/y', 'ab', 'a.cs'));
  });
  it('labels counts', () => {
    expect(holesLabel(1)).toBe('1 rabbit hole');
    expect(holesLabel(2)).toBe('2 rabbit holes');
  });
});
