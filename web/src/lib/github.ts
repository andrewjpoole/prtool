const OWNER = /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$/;
const REPO = /^(?!\.{1,2}$)[A-Za-z0-9._-]{1,100}$/;

/** The GitHub URL of a PR, built only from a strictly valid owner, repo and number; otherwise null. */
export function githubPrUrl(owner: unknown, repo: unknown, number: unknown): string | null {
  if (typeof owner !== 'string' || typeof repo !== 'string' || typeof number !== 'number') return null;
  if (!OWNER.test(owner) || !REPO.test(repo)) return null;
  if (!Number.isSafeInteger(number) || number < 1 || number > 99_999_999) return null;
  return `https://github.com/${owner}/${repo}/pull/${number}`;
}
