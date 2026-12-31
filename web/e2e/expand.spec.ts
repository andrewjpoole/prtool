import type { Locator, Page } from '@playwright/test';
import { expect, test } from './fixtures';

// Per-file "whole file" and the expander rows. The synthetic snapshot has no full text for the changed files, so /api/file is stubbed with a numbered file.
test.use({ tolerateResourceErrors: true });

const STORY = '/s/example-org/example-repo/42/story.json';
const TOTAL = 200;

interface U {
  id: string;
  path: string;
  unit: string;
  kind: string;
  old: { start: number; count: number } | null;
  new: { start: number; count: number } | null;
}

async function stubFile(page: Page, counts?: { n: number }): Promise<void> {
  await page.route('**/api/file/**', (r) => {
    if (counts) counts.n++;
    const u = new URL(r.request().url());
    const from = Number(u.searchParams.get('from') ?? 1);
    const to = Math.min(from + 4999, TOTAL);
    return r.fulfill({ json: { path: u.searchParams.get('path'), side: 'head', repo: null, sha: null, totalLines: TOTAL, from, to, truncated: false, lines: Array.from({ length: to - from + 1 }, (_, i) => ({ n: from + i, text: `unchanged line ${from + i}` })) } });
  });
}

/** A modified file with one hunk, moved to line 60 (old numbers two lower) so there is room above and below. */
async function pick(page: Page): Promise<{ u: U; start: number; end: number; delta: number }> {
  const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
  const units = ((await res.json()) as { units: (U & { text: string })[] }).units.filter((x) => x.unit === 'hunk' && x.kind === 'modify' && x.old && x.new);
  const count = (p: string) => units.filter((x) => x.path === p).length;
  const only = units.find((x) => count(x.path) === 1) ?? units[0]!;
  const START = 60;
  const DELTA = -2;
  await page.route('**/api/story/example-org/example-repo/42/story.json', async (route) => {
    const r = await route.fetch();
    const body = (await r.json()) as { units: (U & { text: string })[]; bookmarks?: unknown };
    for (const x of body.units) {
      if (x.id !== only.id) continue;
      x.new = { start: START, count: x.new!.count };
      x.old = { start: START + DELTA, count: x.old!.count };
      x.text = x.text.replace(/^@@ -\d+(,\d+)? \+\d+(,\d+)? @@/, `@@ -${START + DELTA},${x.old.count} +${START},${x.new.count} @@`);
    }
    if (extra) body.bookmarks = extra;
    await route.fulfill({ response: r, json: body });
  });
  const newLines = only.text.replace(/\n$/, '').split('\n').slice(1).filter((l) => !l.startsWith('-') && !l.startsWith('\\')).length;
  return { u: only, start: START, end: START + newLines, delta: DELTA };
}

let extra: unknown[] | null = null;
test.beforeEach(() => {
  extra = null;
});

const card = (page: Page, u: U): Locator => page.locator(`[data-card][data-unit="${u.id}"]`).first();
const cell = (c: Locator, n: number, side = 'head'): Locator => c.locator(`.gut-btn[data-n="${n}"][data-side="${side}"]`);

test.describe('expand a file', () => {
  test('rows above and below reveal 20 lines at a time with the right old and new numbers; show all; the toggle is accessible', async ({ app: page }) => {
    await stubFile(page);
    const picked = await pick(page);
    const { u, start, delta } = picked;
    let end = picked.end;
    await page.goto(STORY);
    const c = card(page, u);
    await expect(c.locator('pre.diff')).toBeVisible();
    await expect(cell(c, start - 1)).toHaveCount(0);
    const above = c.getByRole('group', { name: 'Unchanged lines above this change' });
    await above.getByRole('button', { name: /Show 20 more lines above/ }).click();
    await expect(cell(c, start - 20)).toBeVisible();
    await expect(cell(c, start - 21)).toHaveCount(0);
    await expect(c.locator('pre.diff')).toContainText(`unchanged line ${start - 1}`);
    // Old and new numbers of a revealed line.
    await expect(cell(c, start - 1 + delta, 'base')).toBeVisible();
    await above.getByRole('button', { name: /Show all/ }).click();
    await expect(cell(c, 1)).toBeVisible();
    await expect(above).toHaveCount(0);
    const below = c.getByRole('group', { name: 'Unchanged lines below this change' });
    const lastNew = await c.locator('.gut-btn[data-side="head"]').evaluateAll((e) => Math.max(...e.map((x) => Number((x as HTMLElement).dataset['n']))));
    end = lastNew + 1;
    await below.getByRole('button', { name: /Show 20 more lines below/ }).click();
    await expect(cell(c, end + 19)).toBeVisible();
    await expect(cell(c, end + 20)).toHaveCount(0);
    await below.getByRole('button', { name: /Show all/ }).click();
    await expect(cell(c, TOTAL)).toBeVisible();
    await expect(c.getByRole('group', { name: /Unchanged lines/ })).toHaveCount(0);
    // Marks work on revealed lines: bookmark one, its gutter icon shows.
    await cell(c, start - 5).click();
    await expect(page.getByRole('group', { name: 'Selected lines' })).toBeVisible();
  });

  test('the Whole file toggle: aria-pressed, remembered per file across reloads, off again', async ({ app: page }) => {
    await stubFile(page);
    const { u } = await pick(page);
    await page.goto(STORY);
    const c = card(page, u);
    const toggle = c.getByRole('button', { name: 'Whole file' });
    await expect(toggle).toHaveAttribute('aria-pressed', 'false');
    await toggle.focus();
    await page.keyboard.press('Enter');
    await expect(toggle).toHaveAttribute('aria-pressed', 'true');
    await expect(cell(c, 1)).toBeVisible();
    await expect(cell(c, TOTAL)).toBeVisible();
    expect(JSON.parse((await page.evaluate(() => localStorage.getItem('prtool.expand'))) ?? '[]')).toContain(u.path);
    await page.reload();
    await expect(c.getByRole('button', { name: 'Whole file' })).toHaveAttribute('aria-pressed', 'true');
    await expect(cell(c, TOTAL)).toBeVisible();
    await c.getByRole('button', { name: 'Whole file' }).click();
    await expect(cell(c, 1)).toHaveCount(0);
    await expect(c.getByRole('button', { name: 'Whole file' })).toHaveAttribute('aria-pressed', 'false');
  });

  test('a bookmark in a collapsed gap reveals just enough lines and scrolls to it', async ({ app: page }) => {
    await stubFile(page);
    const { u, start } = await pick(page);
    const line = start - 12;
    extra = [{ id: 'b1', path: u.path, side: 'head', repo: null, sha: null, from: line, to: line, label: 'In the gap', story: 'story.json', createdAt: '2026-12-01T10:00:00Z' }];
    await page.goto(STORY);
    const c = card(page, u);
    await expect(cell(c, line)).toHaveCount(0);
    await page.locator('.rail-bookmarks').getByRole('link', { name: /In the gap/ }).click();
    await expect(cell(c, line)).toBeVisible();
    await expect(cell(c, line)).toBeFocused();
    await expect(cell(c, line - 1)).toHaveCount(0);
    await expect(page).toHaveURL(new RegExp(`${STORY}$`));
  });

  test('a file that was not fetched explains itself instead of failing silently', async ({ app: page }) => {
    const { u } = await pick(page);
    await page.goto(STORY);
    const c = card(page, u);
    await c.getByRole('group', { name: 'Unchanged lines above this change' }).getByRole('button', { name: /Show/ }).first().click();
    await expect(c.getByRole('alert')).toContainText(/not been fetched|no such file/i);
  });

  test('rendered markdown: Whole file shows the whole rendered document in the first change of the file', async ({ app: page }) => {
    const doc = ['# Whole doc heading', '', 'A paragraph that is not part of any hunk.', '', '## Second heading', '', 'More text.'];
    await page.route('**/api/file/**', (r) => r.fulfill({ json: { path: 'docs/guide.md', side: 'head', repo: null, sha: null, totalLines: doc.length, from: 1, to: doc.length, truncated: false, lines: doc.map((text, i) => ({ n: i + 1, text })) } }));
    await page.goto('/s/example-org/example-repo/43/story.json');
    const cards = page.locator('[data-card]', { hasText: 'docs/guide.md' });
    await expect(cards.first()).toBeVisible();
    const first = cards.first();
    await first.getByRole('button', { name: 'Whole file' }).click();
    await expect(first.getByRole('heading', { name: 'Whole doc heading' })).toBeVisible();
    await expect(first.getByRole('heading', { name: 'Second heading' })).toBeVisible();
    await expect(cards.nth(1)).toContainText('The whole file is shown in the first change of this file.');
    await expect(page.getByRole('heading', { name: 'Whole doc heading' })).toHaveCount(1);
    await first.getByRole('button', { name: 'Whole file' }).click();
    await expect(first.getByRole('heading', { name: 'Whole doc heading' })).toHaveCount(0);
  });
});
