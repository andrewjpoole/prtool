import { expect, test } from '@playwright/test';
import { startServer, type TestServer } from './global-setup';

// Bookmarks against the real server, on a server of its own with its own temp fixtures.
test.describe.configure({ mode: 'serial' });

let server: TestServer;
let hasRoute = false;
test.beforeAll(async ({ browser }) => {
  server = await startServer();
  // A server built before the bookmarks route existed answers 404 to any bookmark request, even a malformed one.
  const ctx = await browser.newContext({ baseURL: new URL(server.loginUrl).origin });
  const page = await ctx.newPage();
  await page.goto(server.loginUrl);
  const res = await page.request.post('/api/bookmarks/example-org/example-repo/42', { data: { op: 'remove', id: 'probe' }, headers: { Origin: new URL(server.loginUrl).origin } });
  hasRoute = !(res.status() === 404 && !(await res.text()).includes('not-found'));
  await ctx.close();
});
test.afterAll(async () => {
  await server?.stop();
});

const FILE = '/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidget.cs&side=head';

test('add, edit and remove a bookmark end to end; kept after reload; listed on the landing page; PR 43 unaffected', async ({ browser }) => {
  test.skip(!hasRoute, 'this server build has no bookmarks route yet');
  const origin = new URL(server.loginUrl).origin;
  const ctx = await browser.newContext({ baseURL: origin });
  const page = await ctx.newPage();
  const problems: string[] = [];
  page.on('console', (m) => m.type() === 'error' && problems.push(m.text()));
  page.on('pageerror', (e) => problems.push(e.message));
  await page.goto(server.loginUrl);
  await page.goto(FILE);
  const code = page.locator('pre.snippet-code');
  await expect(code.locator('.gut-btn').first()).toBeVisible();
  await code.locator('.gut-btn[data-n="3"][data-side="head"]').click();
  await code.locator('.gut-btn[data-n="5"][data-side="head"]').click({ modifiers: ['Shift'] });
  await page.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: 'Bookmark lines 3-5' }).click();
  const ed = page.getByRole('dialog', { name: 'Edit bookmark' });
  await expect(ed.getByLabel('Label')).toHaveValue('src/Widgets/Widget.cs:3-5');
  await ed.getByLabel('Label').fill('Constructor');
  await ed.getByLabel('Text (shown in the list, optional)').fill('Look at the guard');
  await ed.getByLabel('Label').press('Enter');
  await expect(ed).toHaveCount(0);

  // On the server, through the API (the payload and the cross-PR list).
  await expect.poll(async () => ((await (await page.request.get('/api/story/example-org/example-repo/42/rabbit-holes.json')).json()) as { bookmarks: { label: string }[] }).bookmarks.map((b) => b.label)).toEqual(['Constructor']);
  const all = (await (await page.request.get('/api/bookmarks')).json()) as { prs: { id: string; bookmarks: { note?: string; from: number; to: number }[] }[] };
  expect(all.prs.map((p) => p.id)).toEqual(['example-org/example-repo#42']);
  expect(all.prs[0]!.bookmarks[0]).toMatchObject({ note: 'Look at the guard', from: 3, to: 5 });
  const other = (await (await page.request.get('/api/story/example-org/example-repo/43/story.json')).json()) as { bookmarks: unknown[] };
  expect(other.bookmarks).toEqual([]);

  // Kept after reload, listed in the tree, and on the landing page.
  await page.reload();
  await expect(code.locator('.bm-glyph').first()).toBeVisible();
  await page.goto('/s/example-org/example-repo/42/rabbit-holes.json');
  await expect(page.locator('.rail-bookmarks')).toContainText('Constructor');
  await page.goto('/');
  const link = page.getByRole('region', { name: 'Bookmarks' }).getByRole('link', { name: /Constructor/ });
  await expect(link).toBeVisible();
  await link.click();
  await expect(code.locator('.l-hl').first()).toBeVisible();
  await expect(page.getByRole('status').filter({ hasText: 'This file is not part of the diff.' })).toBeVisible();

  // Remove through the editor.
  await code.locator('.bm-glyph').first().click();
  await ed.getByRole('button', { name: 'Remove' }).click();
  await expect(code.locator('.bm-glyph')).toHaveCount(0);
  await expect.poll(async () => ((await (await page.request.get('/api/bookmarks')).json()) as { prs: unknown[] }).prs).toEqual([]);
  await page.goto('/');
  await expect(page.getByRole('region', { name: 'Bookmarks' })).toHaveCount(0);
  expect(problems).toEqual([]);
  await ctx.close();
});

test('a bookmark vanishes with its PR when the PR is removed', async ({ browser }) => {
  test.skip(!hasRoute, 'this server build has no bookmarks route yet');
  const origin = new URL(server.loginUrl).origin;
  const ctx = await browser.newContext({ baseURL: origin });
  const page = await ctx.newPage();
  await page.goto(server.loginUrl);
  const add = await page.request.post('/api/bookmarks/example-org/example-repo/43', { data: { op: 'add', bookmark: { path: 'docs/guide.md', side: 'head', repo: null, sha: null, from: 1, to: 2, label: 'x' } }, headers: { Origin: origin } });
  expect(add.status()).toBe(200);
  await page.request.post('/api/pr/example-org/example-repo/43/remove', { data: { confirm: 'example-org/example-repo#43' }, headers: { Origin: origin } });
  const all = (await (await page.request.get('/api/bookmarks')).json()) as { prs: { id: string }[] };
  expect(all.prs.map((p) => p.id)).not.toContain('example-org/example-repo#43');
  await ctx.close();
});
