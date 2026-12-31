import { describe, expect, it } from 'vitest';
import { githubPrUrl } from './github';

describe('githubPrUrl', () => {
  it('builds the URL for valid names', () => {
    expect(githubPrUrl('example-org', 'example-repo', 42)).toBe('https://github.com/example-org/example-repo/pull/42');
    expect(githubPrUrl('a', 'my.repo_x-1', 1)).toBe('https://github.com/a/my.repo_x-1/pull/1');
    expect(githubPrUrl('.github-x'.slice(1), '.github', 7)).toBe('https://github.com/github-x/.github/pull/7');
  });
  it('refuses hostile or malformed owner and repo', () => {
    for (const bad of ['', '../x', 'a/b', 'a b', 'javascript:alert(1)', 'a?x=1', 'a#b', 'a\\b', 'a%2fb', 'é', 'a\nb']) {
      expect(githubPrUrl(bad, 'r', 1)).toBeNull();
      expect(githubPrUrl('o', bad, 1)).toBeNull();
    }
    expect(githubPrUrl('-a', 'r', 1)).toBeNull();
    expect(githubPrUrl('a'.repeat(40), 'r', 1)).toBeNull();
    for (const bad of ['.', '..', 'x'.repeat(101)]) expect(githubPrUrl('o', bad, 1)).toBeNull();
    expect(githubPrUrl(null, 'r', 1)).toBeNull();
    expect(githubPrUrl('o', undefined, 1)).toBeNull();
  });
  it('refuses a number that is not a positive, sane integer', () => {
    for (const bad of [0, -1, 1.5, NaN, Infinity, 1e12, Number.MAX_SAFE_INTEGER + 2, '42' as unknown as number]) expect(githubPrUrl('o', 'r', bad)).toBeNull();
  });
});
