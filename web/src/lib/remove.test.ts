import { describe, expect, it } from 'vitest';
import { confirmMatches, confirmString, groupByPr, outcomeOf, parseRemoved, removePath } from './remove';

const r = { owner: 'example-org', repo: 'example-repo', number: 42 };

describe('confirmation', () => {
  it('is exactly owner/repo#n', () => {
    expect(confirmString(r)).toBe('example-org/example-repo#42');
    expect(confirmMatches('example-org/example-repo#42', r)).toBe(true);
    expect(confirmMatches('  example-org/example-repo#42\n', r)).toBe(true);
    for (const bad of ['', 'example-org/example-repo', 'example-org/example-repo#4', 'example-org/example-repo#42x', 'Example-org/example-repo#42', 'example-org/example-repo #42', 'example-repo#42', '42']) expect(confirmMatches(bad, r)).toBe(false);
  });
  it('the route is built from encoded parts', () => {
    expect(removePath(r)).toBe('/api/pr/example-org/example-repo/42/remove');
    expect(removePath({ owner: 'a/b', repo: '../x', number: 1 })).toBe('/api/pr/a%2Fb/..%2Fx/1/remove');
  });
});

describe('grouping and responses', () => {
  it('groups story files by PR, keeping order', () => {
    const f = (n: number, file: string) => ({ owner: 'o', repo: 'r', number: n, file });
    const g = groupByPr([f(2, 'a.json'), f(1, 'b.json'), f(2, 'c.json')]);
    expect(g.map((x) => [x.key, x.files.map((y) => y.file)])).toEqual([['o/r#2', ['a.json', 'c.json']], ['o/r#1', ['b.json']]]);
  });
  it('parses a removal body defensively', () => {
    expect(parseRemoved({ removed: { snapshot: true, stories: 2, reviews: true } })).toEqual({ snapshot: true, stories: 2, reviews: true });
    for (const bad of [null, undefined, 5, 'x', {}, { removed: 3 }]) expect(parseRemoved(bad)).toEqual({ snapshot: false, stories: 0, reviews: false });
  });
  it('maps responses to outcomes', () => {
    expect(outcomeOf({ ok: true, data: { removed: { snapshot: true, stories: 1, reviews: false } } }).kind).toBe('removed');
    expect(outcomeOf({ ok: false, error: { kind: 'not-found' } }).kind).toBe('gone');
    expect(outcomeOf({ ok: false, error: { kind: 'server', status: 409, message: 'x' } }).kind).toBe('mismatch');
    expect(outcomeOf({ ok: false, error: { kind: 'server', status: 500, message: 'boom' } })).toMatchObject({ kind: 'error' });
    expect(outcomeOf({ ok: false, error: { kind: 'server', status: 400, message: 'bad' } })).toMatchObject({ kind: 'error' });
    expect(outcomeOf({ ok: false, error: { kind: 'forbidden' } })).toMatchObject({ kind: 'error' });
    const n = outcomeOf({ ok: false, error: { kind: 'network', message: 'offline' } });
    expect(n).toMatchObject({ kind: 'error' });
  });
});
