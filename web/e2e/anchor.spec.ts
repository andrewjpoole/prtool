import type { Page } from '@playwright/test';
import { expect, STORY, test } from './fixtures';
import { makeStory, routeStory } from './synthetic';

/** The first card that starts at or below the header, with its distance from the header. */
async function firstVisible(page: Page) {
  return page.evaluate(() => {
    const hb = document.querySelector('header.top')!.getBoundingClientRect().bottom;
    for (const c of document.querySelectorAll<HTMLElement>('[data-card]')) {
      const r = c.getBoundingClientRect();
      if (r.top >= hb) return { key: c.dataset['card']!, offset: r.top - hb };
    }
    return null;
  });
}

async function setup(page: Page, query: string) {
  await routeStory(page, makeStory(300, { groups: 8 }));
  await page.goto(STORY + query);
  await expect(page.getByText(/Reviewed 0 of 300/)).toBeVisible();
  // the middle of the list: the start of group 4
  await page.evaluate(() => {
    const el = document.getElementById('g-4')!;
    const hb = document.querySelector('header.top')!.getBoundingClientRect().bottom;
    window.scrollBy(0, el.getBoundingClientRect().top - hb + 300);
  });
  await page.waitForTimeout(100);
}

const markGroup = (page: Page, index: number) =>
  page.locator(`#g-${index}`).getByRole('button', { name: 'Mark group reviewed' }).evaluate((b: HTMLElement) => b.click());

test('Hide reviewed: marking a group entirely above the viewport does not move what you are looking at', async ({ app: page }) => {
  await setup(page, '?hide=1');
  const before = (await firstVisible(page))!;
  const y = await page.evaluate(() => window.scrollY);
  await markGroup(page, 0);
  await expect(page.getByText(/Reviewed 3[0-9] of 300/)).toBeVisible();
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBeLessThan(y - 500);
  const after = (await firstVisible(page))!;
  expect(after.key).toBe(before.key);
  expect(Math.abs(after.offset - before.offset)).toBeLessThanOrEqual(2);
  // and again for a second group above
  await markGroup(page, 1);
  await expect(page.getByText(/Reviewed 7[0-9] of 300|Reviewed 6[0-9] of 300/)).toBeVisible();
  const again = (await firstVisible(page))!;
  expect(again.key).toBe(before.key);
  expect(Math.abs(again.offset - before.offset)).toBeLessThanOrEqual(2);
});

test('Hide reviewed: marking the card in front of you lets the next one take its place', async ({ app: page }) => {
  await setup(page, '?hide=1');
  const first = (await firstVisible(page))!;
  const card = page.locator(`[data-card="${first.key}"]`);
  await card.locator('.path').click();
  await expect(card).toHaveClass(/focused/);
  await page.keyboard.press('r');
  await expect(page.getByText(/Reviewed 1 of 300/)).toBeVisible();
  await expect(page.locator(`[data-card="${first.key}"]`)).toHaveCount(0);
  // the next card sits where the marked one was
  await expect
    .poll(async () => {
      const f = (await firstVisible(page))!;
      return f.key !== first.key && Math.abs(f.offset - first.offset) <= 2;
    })
    .toBe(true);
});

test('Hide reviewed off: a bulk mark above the viewport moves nothing you can see', async ({ app: page }) => {
  await setup(page, '');
  const before = (await firstVisible(page))!;
  await markGroup(page, 0);
  await expect(page.getByText(/Reviewed 3[0-9] of 300/)).toBeVisible();
  const after = (await firstVisible(page))!;
  expect(after.key).toBe(before.key);
  expect(Math.abs(after.offset - before.offset)).toBeLessThanOrEqual(2);
});

test('Hide reviewed: marking everything keeps the page usable (nothing to anchor to)', async ({ app: page }) => {
  await setup(page, '?hide=1');
  await page.getByRole('button', { name: 'Mark everything reviewed' }).click();
  await expect(page.getByText(/Reviewed 300 of 300/)).toBeVisible();
  await expect(page.getByRole('article')).toHaveCount(0);
});
