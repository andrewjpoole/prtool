import type { Page } from '@playwright/test';
import { expect, openStory, test } from './fixtures';

const toolbar = (p: Page) => p.getByRole('toolbar', { name: 'Tree panel' });
const nav = (p: Page, name: string) => p.getByRole('navigation', { name });

const inside = (inner: { x: number; y: number; width: number; height: number }, outer: { x: number; y: number; width: number; height: number }) =>
  inner.x >= outer.x - 0.5 && inner.y >= outer.y - 0.5 && inner.x + inner.width <= outer.x + outer.width + 0.5 && inner.y + inner.height <= outer.y + outer.height + 0.5;

test('the view switcher and Hide tree live in the tree panel, not in the top header', async ({ app: page }) => {
  await openStory(page);
  const header = page.locator('header.top');
  for (const name of ['Story', 'Files', 'Category', 'Hide tree', 'Show tree']) await expect(header.getByRole('button', { name, exact: true })).toHaveCount(0);
  const bar = toolbar(page);
  for (const name of ['Story', 'Files', 'Category', 'Hide tree']) await expect(bar.getByRole('button', { name, exact: true })).toBeVisible();
  // the header sits inside the rail column, above the tree
  const rail = (await page.locator('.rail-wrap').boundingBox())!;
  const b = (await bar.boundingBox())!;
  const tree = (await nav(page, 'Groups').boundingBox())!;
  expect(inside(b, rail)).toBe(true);
  expect(b.y + b.height).toBeLessThanOrEqual(tree.y + 1);
});

test('focus order: panel header controls come before the tree', async ({ app: page }) => {
  await openStory(page);
  await toolbar(page).getByRole('button', { name: 'Story', exact: true }).focus();
  await page.keyboard.press('Tab');
  await expect(toolbar(page).getByRole('button', { name: 'Files', exact: true })).toBeFocused();
  await page.keyboard.press('Tab');
  await page.keyboard.press('Tab');
  await expect(toolbar(page).getByRole('button', { name: 'Hide tree' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(nav(page, 'Groups').locator('button, summary').first()).toBeFocused();
});

test('switching views from the panel header changes the tree and the page; 1/2/3 still work', async ({ app: page }) => {
  await openStory(page);
  await toolbar(page).getByRole('button', { name: 'Files', exact: true }).click();
  await expect(nav(page, 'Files')).toBeVisible();
  await expect(page).toHaveURL(/view=files/);
  await toolbar(page).getByRole('button', { name: 'Category', exact: true }).click();
  await expect(nav(page, 'Categories')).toBeVisible();
  await page.keyboard.press('1');
  await expect(nav(page, 'Groups')).toBeVisible();
  await expect(toolbar(page).getByRole('button', { name: 'Story', exact: true })).toHaveAttribute('aria-pressed', 'true');
});

test('the tree scrolls under a header that stays put', async ({ app: page }) => {
  await openStory(page, '?view=files');
  const before = (await toolbar(page).boundingBox())!;
  await nav(page, 'Files').evaluate((n) => n.scrollTo(0, 400));
  await page.evaluate(() => window.scrollTo(0, 600));
  const after = (await toolbar(page).boundingBox())!;
  expect(after.y).toBeCloseTo(before.y, 0);
  await expect(toolbar(page)).toBeInViewport();
});

test('hidden tree leaves a strip with Expand and the three views, which still switch views', async ({ app: page }) => {
  await openStory(page);
  await toolbar(page).getByRole('button', { name: 'Hide tree' }).click();
  await expect(nav(page, 'Groups')).toHaveCount(0);
  const strip = toolbar(page);
  await expect(strip.getByRole('button', { name: 'Expand tree panel' })).toBeVisible();
  for (const [name, short] of [['Story', 'S'], ['Files', 'F'], ['Category', 'C']] as const) {
    const b = strip.getByRole('button', { name, exact: true });
    await expect(b).toHaveText(short);
    await expect(b).toHaveAttribute('title', name);
  }
  // the strip reserves its width: it never overlaps the content
  const s = (await strip.boundingBox())!;
  const m = (await page.locator('main.main').boundingBox())!;
  expect(s.x + s.width).toBeLessThanOrEqual(m.x + 0.5);
  // by keyboard
  await strip.getByRole('button', { name: 'Files', exact: true }).focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/view=files/);
  await expect(page.getByRole('heading', { level: 2 }).first()).toBeVisible();
  await strip.getByRole('button', { name: 'Category', exact: true }).click();
  await expect(page).toHaveURL(/view=cat/);
  await expect(strip.getByRole('button', { name: 'Category', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(nav(page, 'Categories')).toHaveCount(0);
  await strip.getByRole('button', { name: 'Expand tree panel' }).click();
  await expect(nav(page, 'Categories')).toBeVisible();
});

test('at the narrowest width both controls stay visible inside the panel, even with a larger font', async ({ app: page }) => {
  await openStory(page);
  const sep = page.getByRole('separator', { name: 'Resize tree panel' });
  await sep.focus();
  await page.keyboard.press('Home');
  const rail = (await page.locator('.rail-wrap').boundingBox())!;
  expect(Math.round(rail.width)).toBe(240);
  // Simulate a wider font than the machine's default (CI fonts are wider than macOS ones): the header must wrap, not clip.
  // Through the DOM (CSSOM), not a <style> tag: our CSP rightly refuses inline stylesheets.
  await page.evaluate(() => {
    for (const b of document.querySelectorAll<HTMLElement>('.rail-head button')) {
      b.style.fontSize = '14px';
      b.style.letterSpacing = '0.4px';
    }
  });
  const bar = toolbar(page);
  const barBox = (await bar.boundingBox())!;
  expect(inside(barBox, rail)).toBe(true);
  for (const name of ['Story', 'Files', 'Category', 'Hide tree']) {
    const b = (await bar.getByRole('button', { name, exact: true }).boundingBox())!;
    expect(inside(b, rail), name).toBe(true);
    expect(inside(b, barBox), name).toBe(true);
  }
  // labels are not cut off
  const clipped = await bar.getByRole('group', { name: 'View' }).getByRole('button').evaluateAll((bs) => bs.filter((b) => b.scrollWidth > b.clientWidth).map((b) => b.textContent));
  expect(clipped).toEqual([]);
});

test('a narrow viewport starts with the strip and its view buttons', async ({ app: page }) => {
  await page.setViewportSize({ width: 800, height: 700 });
  await openStory(page);
  await expect(toolbar(page).getByRole('button', { name: 'Expand tree panel' })).toBeVisible();
  await toolbar(page).getByRole('button', { name: 'Files', exact: true }).click();
  await expect(page).toHaveURL(/view=files/);
});
