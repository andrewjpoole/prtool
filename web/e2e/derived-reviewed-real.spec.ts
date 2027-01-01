import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { startServer, type TestServer } from './global-setup';

// Derived "reviewed" from marked line ranges, against the real server on a server of its own (an added file is markable there).
test.describe.configure({ mode: 'serial' });

let server: TestServer;
test.beforeAll(async () => {
  server = await startServer();
});
test.afterAll(async () => {
  await server?.stop();
});

const STORY = (view: string) => `/s/example-org/example-repo/42/story.json?view=${view}`;
const PATH = 'src/Widgets/WidgetOptions.cs';

async function open(page: Page, url: string): Promise<void> {
  await page.goto(server.loginUrl);
  await page.goto(url);
}

const reviewedText = (page: Page) => page.getByText(/^Reviewed \d+ of/).first();
const reviewedCount = async (page: Page) => Number((await reviewedText(page).textContent())?.match(/\d+/)?.[0]);

test('covering every line of a file by ranges flips the file header, the card, the tree, the progress and Hide reviewed; unmarking the file clears the ranges', async ({ browser }) => {
  const ctx = await browser.newContext({ baseURL: new URL(server.loginUrl).origin });
  const page = await ctx.newPage();
  await open(page, STORY('files'));
  const section = page.locator('section.file', { has: page.locator('h2.path', { hasText: PATH }) });
  const head = section.locator('.file-head');
  const cardBtn = section.locator('article .card-head .mark');
  await expect(head.getByRole('button', { name: 'Mark file reviewed' })).toBeVisible();
  const before = await reviewedCount(page);
  // Mark the file's lines in several ranges through the selection bar.
  const lines = section.locator('.gut-btn[data-side="head"]');
  const nums = (await lines.evaluateAll((els) => els.map((e) => Number(e.getAttribute('data-n'))))).filter((n, i, a) => a.indexOf(n) === i);
  expect(nums.length).toBeGreaterThanOrEqual(3);
  const mid = Math.floor(nums.length / 2);
  const chunks: [number, number][] = [[nums[0]!, nums[mid - 1]!], [nums[mid]!, nums[nums.length - 1]!]];
  for (const [i, [a, b]] of chunks.entries()) {
    await section.locator(`.gut-btn[data-n="${a}"][data-side="head"]`).first().click();
    if (b !== a) await section.locator(`.gut-btn[data-n="${b}"][data-side="head"]`).first().click({ modifiers: ['Shift'] });
    await section.getByRole('group', { name: 'Selected lines' }).getByRole('button', { name: /^Mark .* reviewed$/ }).click();
    await expect(section.locator(`.gut-btn[data-n="${a}"][data-side="head"]`).first()).toHaveAttribute('aria-label', /reviewed$/);
    if (i === 0) await expect(head.getByRole('button', { name: 'Mark file reviewed' })).toBeVisible();
  }
  // Now everything flips.
  await expect(head.getByRole('button', { name: 'Unmark file' })).toBeVisible();
  await expect(cardBtn.first()).toHaveText(/Unmark/);
  await expect.poll(() => reviewedCount(page)).toBe(before + 1);
  // Survives a reload: the ranges are on the server, the flip is derived again.
  await page.reload();
  await expect(page.locator('section.file', { has: page.locator('h2.path', { hasText: PATH }) }).locator('.file-head').getByRole('button', { name: 'Unmark file' })).toBeVisible();
  // The tree (Story view) shows it reviewed, and Hide reviewed hides it.
  await page.goto(STORY('story'));
  await expect.poll(() => reviewedCount(page)).toBe(before + 1);
  await page.goto(STORY('files'));
  await page.getByRole('button', { name: 'Hide reviewed' }).click();
  await expect(page.locator('section.file', { has: page.locator('h2.path', { hasText: PATH }) })).toHaveCount(0);
  await page.getByRole('button', { name: 'Hide reviewed' }).click();
  // Unmarking the file clears the ranges on the server.
  await page.locator('section.file', { has: page.locator('h2.path', { hasText: PATH }) }).locator('.file-head').getByRole('button', { name: 'Unmark file' }).click();
  await expect(page.locator('section.file', { has: page.locator('h2.path', { hasText: PATH }) }).locator('.file-head').getByRole('button', { name: 'Mark file reviewed' })).toBeVisible();
  await expect.poll(async () => ((await (await page.request.get('/api/story/example-org/example-repo/42/story.json')).json()) as { reviewedRanges: { path: string }[] }).reviewedRanges.filter((r) => r.path === PATH).length).toBe(0);
  await page.reload();
  await expect(page.locator('section.file', { has: page.locator('h2.path', { hasText: PATH }) }).locator('.file-head').getByRole('button', { name: 'Mark file reviewed' })).toBeVisible();
  await ctx.close();
});
