import { describe, expect, it } from 'vitest';
import { classify } from './api';
import { parseDiff, formatRange } from './diff';
import { commandFor, isTypingTarget } from './keys';
import { buildQuery, parseQuery } from './query';
import { parseRoute, storyPath } from './route';

describe('query', () => {
  it('parses and rebuilds view and hide', () => {
    expect(parseQuery('')).toEqual({ view: 'story', hide: false });
    expect(parseQuery('?view=files&hide=1')).toEqual({ view: 'files', hide: true });
    expect(parseQuery('?view=bogus&hide=yes')).toEqual({ view: 'story', hide: false });
    expect(buildQuery({ view: 'story', hide: false })).toBe('');
    expect(buildQuery({ view: 'cat', hide: true })).toBe('?view=cat&hide=1');
  });
});

describe('route', () => {
  it('parses index, story and unknown', () => {
    expect(parseRoute('/')).toEqual({ kind: 'index' });
    const r = parseRoute('/s/o/r.x/42/story.json');
    expect(r).toEqual({ kind: 'story', ref: { owner: 'o', repo: 'r.x', number: 42, file: 'story.json' } });
    if (r.kind === 'story') expect(storyPath(r.ref)).toBe('/s/o/r.x/42/story.json');
    expect(parseRoute('/s/o/r/x/story.json').kind).toBe('unknown');
    expect(parseRoute('/s/../r/1/story.json').kind).toBe('unknown');
    expect(parseRoute('/nope').kind).toBe('unknown');
  });
});

describe('diff', () => {
  it('classifies lines and drops one trailing empty line', () => {
    const lines = parseDiff('@@ -1 +1 @@\n a\n-b\n+c\r\n', true);
    expect(lines.map((l) => l.kind)).toEqual(['hunk', 'ctx', 'del', 'add']);
    expect(lines[3]!.text).toBe('+c');
  });

  it('does not colour whole-file header text', () => {
    expect(parseDiff('rename from a\n+x', false).map((l) => l.kind)).toEqual(['meta', 'meta']);
  });

  it('keeps blank lines inside the text', () => {
    expect(parseDiff(' a\n\n b', true)).toHaveLength(3);
  });

  it('formats ranges', () => {
    expect(formatRange({ start: 3, count: 4 }, '-')).toBe('-3,4');
    expect(formatRange(null, '+')).toBe('+0,0');
  });
});

describe('keys', () => {
  const k = (key: string, target: unknown = { tagName: 'BODY' }, mods = {}) => ({
    key,
    ctrlKey: false,
    metaKey: false,
    altKey: false,
    target,
    ...mods,
  });

  it('maps keys to commands', () => {
    expect(commandFor(k('j'))).toBe('next');
    expect(commandFor(k('k'))).toBe('prev');
    expect(commandFor(k('r'))).toBe('review');
    expect(commandFor(k('h'))).toBe('hide');
    expect(commandFor(k('b'))).toBe('rail');
    expect(commandFor(k('e'))).toBe('edit');
    expect(commandFor(k('e', { tagName: 'TEXTAREA' }))).toBeNull();
    expect(commandFor(k('2'))).toBe('view-files');
    expect(commandFor(k('?'))).toBe('help');
    expect(commandFor(k('x'))).toBeNull();
  });

  it('ignores typing targets and modifiers', () => {
    expect(commandFor(k('j', { tagName: 'INPUT' }))).toBeNull();
    expect(commandFor(k('j', { tagName: 'textarea' }))).toBeNull();
    expect(commandFor(k('j', { tagName: 'DIV', isContentEditable: true }))).toBeNull();
    expect(commandFor(k('r', undefined, { metaKey: true }))).toBeNull();
    expect(commandFor(k('r', undefined, { ctrlKey: true }))).toBeNull();
    expect(isTypingTarget(null)).toBe(false);
  });

  it('leaves Enter on buttons to the browser', () => {
    expect(commandFor(k('Enter', { tagName: 'BUTTON' }))).toBeNull();
    expect(commandFor(k('Enter', { tagName: 'ARTICLE' }))).toBe('toggle');
  });
});

describe('api errors', () => {
  it('classifies statuses', () => {
    expect(classify(404, { error: 'not-found' })).toEqual({ kind: 'not-found' });
    expect(classify(403, undefined)).toEqual({ kind: 'forbidden' });
    expect(classify(422, { error: 'invalid', violations: ['a', 3, 'b'] })).toEqual({ kind: 'invalid', violations: ['a', 'b'] });
    expect(classify(422, { error: 'invalid', message: 'm' })).toEqual({ kind: 'invalid', violations: ['m'] });
    expect(classify(500, { error: 'load', message: 'boom' })).toEqual({ kind: 'server', status: 500, message: 'boom' });
    expect(classify(502, undefined)).toEqual({ kind: 'server', status: 502, message: 'HTTP 502' });
  });
});
