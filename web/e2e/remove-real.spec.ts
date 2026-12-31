import { expect, test } from '@playwright/test';
import { startServer, type TestServer } from './global-setup';

// The real remove route, on a server of its own with its own temp copy of the fixtures: it cannot touch any other test
// or the committed fixtures, whatever the order or the number of workers.
test.describe.configure({ mode: 'serial' });

let server: TestServer;
test.beforeAll(async () => {
  server = await startServer();
});
test.afterAll(async () => {
  await server?.stop();
});

const S43 = '/api/story/example-org/example-repo/43/story.json';
const S42 = '/api/story/example-org/example-repo/42/story.json';
const NAME = 'example-org/example-repo#43';

test('Delete removes everything for the PR on the real server, leaves the other PR alone, and a second delete is already gone', async ({ browser }) => {
  const origin = new URL(server.loginUrl).origin;
  const ctx = await browser.newContext({ baseURL: origin });
  const page = await ctx.newPage();
  const problems: string[] = [];
  page.on('pageerror', (e) => problems.push(e.message));
  await page.goto(server.loginUrl);
  await expect(page.getByRole('heading', { name: 'Stories' })).toBeVisible();

  // A review mark on each PR, made through the API, before the delete.
  const story43 = (await (await page.request.get(S43)).json()) as { units: { id: string }[] };
  const story42 = (await (await page.request.get(S42)).json()) as { units: { id: string }[] };
  const mark = async (n: number, unit: string) =>
    page.request.post(`/api/review/example-org/example-repo/${n}/story.json`, { data: { scope: 'hunk', key: unit, to: true }, headers: { Origin: origin } });
  expect((await mark(43, story43.units[0]!.id)).ok()).toBe(true);
  expect((await mark(42, story42.units[0]!.id)).ok()).toBe(true);
  expect(((await (await page.request.get(S43)).json()) as { reviewed: string[] }).reviewed).toEqual([story43.units[0]!.id]);

  const listed = async () => ((await (await page.request.get('/api/stories')).json()) as { stories: { number: number }[] }).stories.map((x) => x.number);
  expect(await listed()).toContain(43);

  // Through the UI.
  await page.reload();
  await page.getByRole('button', { name: `Remove ${NAME}` }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel(/Type .* to confirm/).fill(NAME);
  const response = page.waitForResponse((r) => r.url().endsWith('/remove'));
  await dialog.getByRole('button', { name: 'Delete', exact: true }).click();
  const res = await response;
  expect(res.status()).toBe(200);
  expect(await res.json()).toEqual({ removed: { snapshot: true, stories: 1, reviews: true } });
  await expect(dialog).toHaveCount(0);
  await expect(page.locator('li.pr-row', { hasText: NAME })).toHaveCount(0);

  // Gone on the server: stories, snapshot-backed views, review marks.
  expect(await listed()).not.toContain(43);
  expect((await page.request.get(S43)).status()).toBe(404);
  expect((await page.request.post('/api/review/example-org/example-repo/43/story.json', { data: { scope: 'hunk', key: story43.units[0]!.id, to: true }, headers: { Origin: origin } })).status()).toBe(404);
  expect((await page.request.get('/api/file/example-org/example-repo/43/story.json?path=docs/guide.md&side=head')).status()).toBe(404);

  // Fetching the story again does not bring a mark back.
  // PR 42 is untouched, marks included.
  const after42 = (await (await page.request.get(S42)).json()) as { reviewed: string[]; units: unknown[] };
  expect(after42.reviewed).toEqual([story42.units[0]!.id]);
  expect(after42.units.length).toBe(story42.units.length);
  expect(await listed()).toContain(42);
  await page.reload();
  await expect(page.locator('li.pr-row', { hasText: 'example-org/example-repo#42' })).toBeVisible();

  // A second delete (here from another tab's stale list) is 404 and the UI treats it as already gone.
  const stale = await ctx.newPage();
  await stale.route('**/api/stories', async (r) => {
    const body = (await (await r.fetch()).json()) as { stories: unknown[] };
    body.stories = [...body.stories, { owner: 'example-org', repo: 'example-repo', number: 43, file: 'story.json' }];
    await r.fulfill({ json: body });
  });
  await stale.goto('/');
  await stale.getByRole('button', { name: `Remove ${NAME}` }).click();
  await stale.getByRole('dialog').getByLabel(/Type .* to confirm/).fill(NAME);
  const second = stale.waitForResponse((r) => r.url().endsWith('/remove'));
  await stale.getByRole('dialog').getByRole('button', { name: 'Delete', exact: true }).click();
  expect((await second).status()).toBe(404);
  await expect(stale.getByRole('dialog')).toHaveCount(0);
  await expect(stale.getByRole('status').filter({ hasText: 'already gone' })).toBeAttached();

  // A wrong confirmation is refused by the server and deletes nothing.
  const wrong = await page.request.post('/api/pr/example-org/example-repo/42/remove', { data: { confirm: 'example-org/example-repo#43' }, headers: { Origin: origin } });
  expect(wrong.status()).toBe(409);
  expect((await page.request.get(S42)).status()).toBe(200);
  expect(problems).toEqual([]);
  await ctx.close();
});
