import { describe, expect, it } from 'vitest';
import { apiFileUrl, filePath, isSafePath, parseFileQuery, parseRoute, storyPath, trailPath } from './route';

const REF = { owner: 'example-org', repo: 'example-repo', number: 42, file: 'story.json' };
const S = '/s/example-org/example-repo/42/story.json';
const SHA = 'a'.repeat(40);

describe('parseRoute: story and trail', () => {
  it('parses the index and a story', () => {
    expect(parseRoute('/')).toEqual({ kind: 'index' });
    expect(parseRoute(S)).toEqual({ kind: 'story', ref: REF });
  });

  it('parses a trail stop', () => {
    expect(parseRoute(`${S}/h/rh1/0`)).toEqual({ kind: 'trail', ref: REF, tourId: 'rh1', step: 0 });
    expect(parseRoute(`${S}/h/Tour_a-b/1234`)).toMatchObject({ kind: 'trail', tourId: 'Tour_a-b', step: 1234 });
  });

  it('round-trips with the builders', () => {
    expect(parseRoute(trailPath(REF, 'rh1', 7))).toEqual({ kind: 'trail', ref: REF, tourId: 'rh1', step: 7 });
    expect(parseRoute(storyPath(REF))).toEqual({ kind: 'story', ref: REF });
  });

  it.each([
    ['trailing slash', `${S}/`],
    ['trail trailing slash', `${S}/h/rh1/0/`],
    ['missing step', `${S}/h/rh1`],
    ['negative step', `${S}/h/rh1/-1`],
    ['leading zero', `${S}/h/rh1/01`],
    ['signed step', `${S}/h/rh1/+1`],
    ['exponent step', `${S}/h/rh1/1e3`],
    ['five digit step', `${S}/h/rh1/12345`],
    ['fractional step', `${S}/h/rh1/1.5`],
    ['tour id starting with a digit', `${S}/h/1abc/0`],
    ['tour id too long', `${S}/h/${'a'.repeat(65)}/0`],
    ['dot-dot tour', `${S}/h/../0`],
    ['encoded dot-dot', `${S}/h/%2e%2e/0`],
    ['encoded slash in tour', `${S}/h/a%2Fb/0`],
    ['encoded story', '/s/example-org/example-repo/42/story%2ejson'],
    ['traversal in owner', '/s/../example-repo/42/story.json'],
    ['story without json', '/s/example-org/example-repo/42/story'],
    ['number too long', '/s/example-org/example-repo/1234567890/story.json'],
    ['backslash', '/s/example-org/example-repo/42/story.json/h/rh1\\0'],
    ['script in tour', `${S}/h/<script>/0`],
    ['other prefix', '/x/example-org/example-repo/42/story.json'],
    ['upper-case h', `${S}/H/rh1/0`],
    ['extra segment', `${S}/h/rh1/0/extra`],
    ['NUL', `${S}/h/rh1/0\u0000`],
    ['newline', `${S}/h/rh1/0\n`],
  ])('rejects %s', (_name, path) => {
    expect(parseRoute(path).kind).toBe('unknown');
  });

  it('gives a reason for an unknown address', () => {
    const r = parseRoute('/nope');
    expect(r.kind === 'unknown' && r.reason.length > 0).toBe(true);
  });
});

describe('parseRoute: file view', () => {
  const F = '/f/example-org/example-repo/42/story.json';

  it('parses path, side and lines', () => {
    expect(parseRoute(F, '?path=src/A.cs&side=head&lines=10-24')).toEqual({
      kind: 'file',
      ref: REF,
      target: { path: 'src/A.cs', side: 'head', from: 10, to: 24 },
    });
  });

  it('defaults to the head side and accepts a single line', () => {
    expect(parseRoute(F, '?path=a.txt&lines=5')).toMatchObject({ kind: 'file', target: { path: 'a.txt', side: 'head', from: 5, to: 5 } });
  });

  it('accepts another repository at a pinned commit', () => {
    const r = parseRoute(F, `?path=src/X.cs&side=head&repo=Other-Org/lib.core&sha=${SHA}`);
    expect(r).toMatchObject({ kind: 'file', target: { repo: 'Other-Org/lib.core', sha: SHA } });
  });

  it('decodes percent-encoded paths (spaces, unicode)', () => {
    expect(parseRoute(F, '?path=docs%2Fmy%20file%C3%A9.md')).toMatchObject({ kind: 'file', target: { path: 'docs/my file\u00e9.md' } });
  });

  it('round-trips with filePath', () => {
    const target = { path: 'src/a b/c&d=e.cs', side: 'base' as const, from: 3, to: 9 };
    const url = filePath(REF, target);
    const [p, q] = url.split('?');
    expect(parseRoute(p ?? '', `?${q ?? ''}`)).toEqual({ kind: 'file', ref: REF, target });
    const other = { path: 'x/y.cs', side: 'head' as const, repo: 'o/r', sha: SHA };
    const [p2, q2] = filePath(REF, other).split('?');
    expect(parseRoute(p2 ?? '', `?${q2 ?? ''}`)).toEqual({ kind: 'file', ref: REF, target: other });
  });

  it.each([
    ['no query', ''],
    ['no path', '?side=head'],
    ['empty path', '?path='],
    ['absolute path', '?path=/etc/passwd'],
    ['dot-dot', '?path=../secret'],
    ['dot-dot inside', '?path=a/../b'],
    ['encoded dot-dot', '?path=a%2F..%2Fb'],
    ['dot segment', '?path=a/./b'],
    ['empty segment', '?path=a//b'],
    ['trailing slash', '?path=a/'],
    ['backslash', '?path=a%5Cb'],
    ['question mark', '?path=a%3Fb'],
    ['hash', '?path=a%23b'],
    ['NUL', '?path=a%00b'],
    ['newline', '?path=a%0Ab'],
    ['bidi override', '?path=a%E2%80%AEb'],
    ['line separator', '?path=a%E2%80%A8b'],
    ['too long', `?path=${'a'.repeat(401)}`],
    ['two paths', '?path=a&path=b'],
    ['two sides', '?path=a&side=head&side=base'],
    ['bad side', '?path=a&side=both'],
    ['upper-case side', '?path=a&side=HEAD'],
    ['inverted lines', '?path=a&lines=9-3'],
    ['zero line', '?path=a&lines=0-3'],
    ['negative lines', '?path=a&lines=-3'],
    ['letters in lines', '?path=a&lines=a-b'],
    ['open range', '?path=a&lines=3-'],
    ['huge lines', '?path=a&lines=1-9999999999'],
    ['repo without sha', '?path=a&repo=o/r'],
    ['sha without repo', `?path=a&sha=${SHA}`],
    ['bad repo', `?path=a&repo=o&sha=${SHA}`],
    ['repo traversal', `?path=a&repo=../r&sha=${SHA}`],
    ['short sha', '?path=a&repo=o/r&sha=abc123'],
    ['upper-case sha', `?path=a&repo=o/r&sha=${'A'.repeat(40)}`],
    ['branch name as sha', '?path=a&repo=o/r&sha=main'],
    ['base side of another repo', `?path=a&side=base&repo=o/r&sha=${SHA}`],
  ])('rejects %s', (_name, query) => {
    const r = parseRoute(F, query);
    expect(r.kind).toBe('unknown');
    expect(r.kind === 'unknown' && r.reason.length > 0).toBe(true);
  });

  it('ignores unknown extra keys rather than failing', () => {
    expect(parseRoute(F, '?path=a.cs&utm=1').kind).toBe('file');
  });

  it('a file route with a bad story name is unknown', () => {
    expect(parseRoute('/f/example-org/example-repo/42/story', '?path=a').kind).toBe('unknown');
  });
});

describe('isSafePath and parseFileQuery', () => {
  it('accepts ordinary paths', () => {
    for (const p of ['a', 'src/A.cs', 'dir with space/x y.md', '.github/workflows/ci.yml', 'a/b..c/d']) expect(isSafePath(p), p).toBe(true);
    expect(isSafePath('a'.repeat(400))).toBe(true);
  });

  it('reports the reason of a refusal', () => {
    const r = parseFileQuery('?path=a&lines=2-1');
    expect(r.ok).toBe(false);
  });
});

describe('apiFileUrl', () => {
  it('builds the server query and encodes the path', () => {
    expect(apiFileUrl(REF, { path: 'a b/c&d.cs', side: 'head' }, { from: 3, to: 20 })).toBe(
      '/api/file/example-org/example-repo/42?path=a+b%2Fc%26d.cs&side=head&from=3&to=20',
    );
  });

  it('adds repo and sha only together, and omits the window for a whole file', () => {
    expect(apiFileUrl(REF, { path: 'x.cs', side: 'head', repo: 'o/r', sha: SHA }, null)).toBe(`/api/file/example-org/example-repo/42?path=x.cs&side=head&repo=o%2Fr&sha=${SHA}`);
    expect(apiFileUrl(REF, { path: 'x.cs', side: 'base' }, null)).toBe('/api/file/example-org/example-repo/42?path=x.cs&side=base');
  });
});
