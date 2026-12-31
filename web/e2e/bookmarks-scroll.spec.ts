import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// A bookmark jump must land the line in view and leave it there: no drifting once the cards around it are drawn. Tall diffs, server mocked.
test.use({ tolerateResourceErrors: true });

const STORY = '/s/example-org/example-repo/42/story.json';
const LINES = 400;
const TARGET = 350;

interface U {
  id: string;
  path: string;
  unit: string;
  old: unknown;
  new: unknown;
  text: string;
}

/** Every hunk becomes LINES lines tall; the bookmark is on a line deep inside the card in the middle of the page. */
async function tall(page: Page, opts: { reviewedBefore?: boolean } = {}): Promise<{ unitId: string }> {
  const res = await page.request.get('/api/story/example-org/example-repo/42/story.json');
  const units = ((await res.json()) as { units: U[] }).units.filter((u) => u.unit === 'hunk');
  const mid = units[Math.floor(units.length * 0.7)]!;
  const before = units.slice(0, Math.floor(units.length * 0.7)).map((u) => u.id);
  await page.route('**/api/story/example-org/example-repo/42/story.json', async (route) => {
    const r = await route.fetch();
    const body = (await r.json()) as { units: U[]; bookmarks?: unknown; reviewed?: string[] };
    for (const u of body.units) {
      if (u.unit !== 'hunk') continue;
      u.old = { start: 1, count: LINES };
      u.new = { start: 1, count: LINES };
      u.text = `@@ -1,${LINES} +1,${LINES} @@\n` + Array.from({ length: LINES }, (_, i) => ` line ${i + 1} of an ordinary function body();`).join('\n');
    }
    body.bookmarks = [{ id: 'b1', path: mid.path, side: 'head', repo: null, sha: null, from: TARGET, to: TARGET + 1, label: 'Deep one', story: 'story.json', createdAt: '2026-12-01T10:00:00Z' }];
    if (opts.reviewedBefore) body.reviewed = before;
    await route.fulfill({ response: r, json: body });
  });
  await page.route('**/api/bookmarks', (route) =>
    route.fulfill({ json: { prs: [{ id: 'example-org/example-repo#42', owner: 'example-org', repo: 'example-repo', number: 42, title: 'PR', bookmarks: [{ id: 'b1', path: mid.path, side: 'head', repo: null, sha: null, from: TARGET, to: TARGET + 1, label: 'Deep one', story: 'story.json', createdAt: '2026-12-01T10:00:00Z' }] }] } }),
  );
  return { unitId: mid.id };
}

const targetOf = (page: Page, unitId: string) => page.locator(`[data-card][data-unit="${unitId}"]`).first().locator(`.gut-btn[data-n="${TARGET}"][data-side="head"]`);

/** After the click: the target's position and the scroll offset, every frame for a while. Nothing may move once it has arrived. */
async function watch(page: Page, unitId: string, act: () => Promise<void>): Promise<{ arrived: number; samples: { t: number; y: number; top: number }[] }> {
  await page.evaluate(([uid, line]) => {
    const w = window as unknown as { __s: { t: number; y: number; top: number }[] };
    w.__s = [];
    const t0 = performance.now();
    const tick = () => {
      const el = document.querySelector(`[data-card][data-unit="${uid}"] .gut-btn[data-n="${line}"][data-side="head"]`);
      const r = el?.getBoundingClientRect();
      w.__s.push({ t: performance.now() - t0, y: scrollY, top: r && r.height > 0 ? r.top : NaN });
      if (performance.now() - t0 < 3500) requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }, [unitId, TARGET] as const);
  await act();
  await page.waitForTimeout(3700);
  const samples = await page.evaluate(() => (window as unknown as { __s: { t: number; y: number; top: number }[] }).__s);
  const header = await page.evaluate(() => (parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--header-h')) || 0));
  const vh = page.viewportSize()!.height;
  // It arrives in the middle band, and from then on neither the scroll offset nor the target moves.
  const ok = (s: { top: number }) => Number.isFinite(s.top) && s.top > header && s.top < vh - 40 && Math.abs(s.top - (vh + header) / 2) < 120;
  const first = samples.findIndex(ok);
  expect(first, 'the target never reached the middle of the view').toBeGreaterThanOrEqual(0);
  // A last small alignment right after arriving (the header settling) is allowed; after that nothing moves.
  const rest = samples.slice(first).filter((x) => x.t >= samples[first]!.t + 400);
  if (rest.length === 0) throw new Error('no samples after arriving');
  const y0 = rest[0]!.y;
  const top0 = rest[0]!.top;
  const moved = rest.filter((s) => Math.abs(s.y - y0) > 1 || Math.abs(s.top - top0) > 1);
  expect(moved, `the page kept moving after arriving: ${JSON.stringify(moved.slice(0, 3))}`).toHaveLength(0);
  return { arrived: samples[first]!.t, samples };
}

test.describe('bookmark jump scrolls once and stays', () => {
  test('from the tree list, to a deep line of a tall card far below', async ({ app: page }) => {
    const { unitId } = await tall(page);
    await page.goto(STORY);
    await expect(page.locator('.rail-bookmarks').getByRole('link', { name: /Deep one/ })).toBeVisible();
    await watch(page, unitId, () => page.locator('.rail-bookmarks').getByRole('link', { name: /Deep one/ }).click());
    await expect(targetOf(page, unitId)).toBeFocused();
    // Focus did not move the page, and no card stays forced open.
    await expect(page.locator('[data-card][data-jump]')).toHaveCount(0);
  });

  test('with reviewed (collapsed) cards before it and the hide-reviewed filter on', async ({ app: page }) => {
    const { unitId } = await tall(page, { reviewedBefore: true });
    await page.goto(`${STORY}?hide=1`);
    await expect(page.locator('.rail-bookmarks').getByRole('link', { name: /Deep one/ })).toBeVisible();
    await watch(page, unitId, () => page.locator('.rail-bookmarks').getByRole('link', { name: /Deep one/ }).click());
    await expect(page).not.toHaveURL(/hide=1/);
  });

  test('from the landing page', async ({ app: page }) => {
    const { unitId } = await tall(page);
    await page.goto('/');
    const link = page.getByRole('region', { name: 'Bookmarks' }).getByRole('link', { name: /Deep one/ });
    await expect(link).toBeVisible();
    await watch(page, unitId, () => link.click());
    await expect(page).toHaveURL(new RegExp(`${STORY}$`));
  });

  test('from the gutter icon of the same line (clicking it edits; the page does not move)', async ({ app: page }) => {
    const { unitId } = await tall(page);
    await page.goto(STORY);
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Deep one/ }).click();
    await expect(targetOf(page, unitId)).toBeFocused();
    await page.waitForTimeout(800);
    const y = await page.evaluate(() => scrollY);
    await page.locator(`[data-card][data-unit="${unitId}"]`).first().locator('.bm-glyph').first().click();
    await expect(page.getByRole('dialog', { name: 'Edit bookmark' })).toBeVisible();
    await page.waitForTimeout(500);
    expect(Math.abs((await page.evaluate(() => scrollY)) - y)).toBeLessThan(2);
  });

  test('reader scrolling during the jump is respected', async ({ app: page }) => {
    await tall(page);
    await page.goto(STORY);
    await page.locator('.rail-bookmarks').getByRole('link', { name: /Deep one/ }).click();
    await page.mouse.wheel(0, -3000);
    await page.waitForTimeout(600);
    const y1 = await page.evaluate(() => scrollY);
    await page.waitForTimeout(800);
    expect(Math.abs((await page.evaluate(() => scrollY)) - y1)).toBeLessThan(2);
  });
});
