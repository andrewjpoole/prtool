import type { Locator, Page, Route } from '@playwright/test';
import { expect, test } from './fixtures';

// GitHub comment threads in the rendered markdown view (both layouts), with /api/comments stubbed.
test.use({ tolerateResourceErrors: true });

const S43 = '/s/example-org/example-repo/43/story.json';
const BASE = '**/api/comments/example-org/example-repo/43';

interface Unit {
  id: string;
  path: string;
  unit: string;
  kind: string;
  text: string;
  new: { start: number; count: number } | null;
}

const comment = (id: string, body: string) => ({ id, databaseId: 1, author: 'reviewer', body, createdAt: '2026-12-01T10:00:00Z', updatedAt: '2026-12-01T10:00:00Z', canUpdate: false, canDelete: false, pending: false, reactions: [] });
const thread = (id: string, path: string, line: number, body: string) => ({ id, resolved: false, outdated: false, path, side: 'RIGHT', line, startLine: null, startSide: null, originalLine: line, canResolve: true, canUnresolve: false, comments: [comment(`${id}-c`, body)] });

async function stub(page: Page, threads: unknown[]): Promise<{ ops: Record<string, unknown>[] }> {
  const s = { ops: [] as Record<string, unknown>[] };
  const doc = { schemaVersion: '1.0', kind: 'prtool-comments', viewer: { login: 'me' }, fetchedAt: new Date().toISOString(), truncated: false, threads, conversation: [], pendingReview: null, cached: true, refreshed: false, throttled: false, cacheDamaged: false };
  await page.route(BASE + '*', (r: Route) => r.fulfill({ json: doc }));
  await page.route(`${BASE}/preview`, (r) => r.fulfill({ json: { nonce: 'n1', op: 'reply', target: { repo: 'example-org/example-repo', number: 43, login: 'me' }, summary: 'reply', expires: '2099-01-01T00:00:00Z' } }));
  await page.route(`${BASE}/op`, (r) => {
    s.ops.push(r.request().postDataJSON() as Record<string, unknown>);
    return r.fulfill({ json: { ok: true, op: 'reply', comments: doc, refreshError: null } });
  });
  return s;
}

/** New-side file lines of a hunk: the first added line, and a blank line no rendered block covers (if the hunk has one). */
async function pick(page: Page): Promise<{ u: Unit; added: number; blank: number | null }> {
  const res = await page.request.get('/api/story/example-org/example-repo/43/story.json');
  const units = ((await res.json()) as { units: Unit[] }).units.filter((x) => x.unit === 'hunk' && x.path === 'docs/guide.md' && x.new);
  for (const u of units) {
    let n = u.new!.start;
    let added: number | null = null;
    let blank: number | null = null;
    for (const l of u.text.replace(/\n$/, '').split('\n').slice(1)) {
      if (l.startsWith('-') || l.startsWith('\\')) continue;
      if (l.startsWith('+') && added === null && l.length > 1) added = n;
      if (l.trim() === '' || l === ' ') blank ??= n;
      n++;
    }
    if (added !== null) return { u, added, blank };
  }
  throw new Error('fixture has no added markdown line');
}

const card = (page: Page, u: Unit): Locator => page.locator(`[data-card][data-unit="${u.id}"]`).first();

for (const layout of ['side', 'inline'] as const) {
  test(`rendered ${layout}: a thread sits under its block, and reply works through the same thread card`, async ({ app: page }) => {
    const { u, added } = await pick(page);
    const s = await stub(page, [thread('T1', u.path, added, 'Rendered thread')]);
    await page.addInitScript((l) => localStorage.setItem('prtool.md.layout', l), layout);
    await page.goto(S43);
    const c = card(page, u);
    await expect(c.locator(`.md-diff.md-${layout}`)).toBeVisible();
    const t = c.locator('[data-thread="T1"]');
    await expect(t).toBeVisible();
    await expect(t).toContainText('Rendered thread');
    // It is in a slot, directly after a row, not at the end of the view.
    expect(await t.evaluate((el) => !!el.closest('.md-slot') && el.closest('.md-slot')!.previousElementSibling?.classList.contains('md-row'))).toBe(true);
    await t.getByRole('button', { name: 'Reply…' }).click();
    await t.getByRole('textbox', { name: 'Reply' }).fill('Answer');
    await t.getByRole('button', { name: 'Reply', exact: true }).click();
    await expect.poll(() => s.ops.length).toBe(1);
    expect(s.ops[0]).toMatchObject({ op: 'reply', threadId: 'T1', body: 'Answer', nonce: 'n1' });
  });
}

test('a thread on a line no block covers goes to "Comments not shown inline"; hiding comments hides both; the hint points to Raw', async ({ app: page }) => {
  const { u, added, blank } = await pick(page);
  test.skip(blank === null, 'fixture hunk has no blank line');
  await stub(page, [thread('T1', u.path, added, 'Under a block'), thread('T2', u.path, blank!, 'On a blank line')]);
  await page.goto(S43);
  const c = card(page, u);
  await expect(c.locator('[data-thread="T1"]')).toBeVisible();
  const group = c.locator('.md-unmapped');
  await expect(group).toContainText('Comments not shown inline (1)');
  await expect(group.locator('[data-thread="T2"]')).toBeVisible();
  await expect(c.locator('.md-hint')).toContainText('Switch to Raw to mark or comment on specific lines');
  await page.getByRole('button', { name: 'Comments', exact: true }).click();
  await expect(c.locator('[data-thread]')).toHaveCount(0);
});

test('the rendered file page shows a thread under its block, and one on no block in the unmapped group', async ({ app: page }) => {
  await stub(page, [thread('T1', 'docs/guide.md', 1, 'On the first block'), thread('T2', 'docs/guide.md', 100000, 'Past the end')]);
  await page.goto(`/f/example-org/example-repo/43/story.json?path=${encodeURIComponent('docs/guide.md')}&side=head`);
  await expect(page.locator('.md-doc')).toBeVisible();
  const t = page.locator('.md-doc [data-thread="T1"]');
  await expect(t).toBeVisible();
  expect(await t.evaluate((el) => el.closest('.md-slot')!.previousElementSibling?.classList.contains('md-blk'))).toBe(true);
  await expect(page.locator('.md-unmapped')).toContainText('Comments not shown inline (1)');
});
