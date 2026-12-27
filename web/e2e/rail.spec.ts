import type { Page } from '@playwright/test';
import { expect, STORY, test } from './fixtures';
import { makeStory, routeStory } from './synthetic';

/** The first top-level rail entry must be fully visible under the header whenever the rail is scrolled to its top. */
async function expectFirstItemVisible(page: Page, label: string) {
  const info = await page.evaluate(() => {
    const header = document.querySelector('header.top')!.getBoundingClientRect();
    const rail = document.querySelector('nav.rail')!;
    const railBox = rail.getBoundingClientRect();
    const first = rail.querySelector('button, summary')!.getBoundingClientRect();
    return { headerBottom: header.bottom, railTop: railBox.top, railScroll: rail.scrollTop, firstTop: first.top, firstBottom: first.bottom, vh: innerHeight, railBottom: railBox.bottom };
  });
  const msg = `${label}: ${JSON.stringify(info)}`;
  if (info.railScroll === 0) {
    expect(info.firstTop, msg).toBeGreaterThanOrEqual(info.headerBottom - 0.5);
    expect(info.firstBottom, msg).toBeLessThanOrEqual(info.vh);
  }
  expect(info.railTop, msg).toBeGreaterThanOrEqual(info.headerBottom - 0.5);
  expect(info.railBottom, msg).toBeLessThanOrEqual(info.vh + 0.5);
}

test.describe('rail stays usable', () => {
  test.beforeEach(async ({ app: page }) => {
    await routeStory(page, makeStory(120, { longPaths: true, title: 'A very long pull request title '.repeat(6) }));
    await page.goto(STORY);
    await expect(page.getByText(/Reviewed 0 of 120/)).toBeVisible();
  });

  test('after scrolling, opening the description panel, resizing and switching views', async ({ app: page }) => {
    await expectFirstItemVisible(page, 'initial');
    for (const y of [300, 2500, 6000, 100000]) {
      await page.evaluate((v) => window.scrollTo(0, v), y);
      await expectFirstItemVisible(page, `scroll ${y}`);
    }
    await page.getByText('PR description and commits').click();
    await expect.poll(() => page.evaluate(() => Math.abs(document.querySelector('.rail-wrap')!.getBoundingClientRect().top - document.querySelector('header.top')!.getBoundingClientRect().bottom))).toBeLessThan(1);
    await expectFirstItemVisible(page, 'panel open');
    await page.evaluate(() => window.scrollTo(0, 3000));
    await expectFirstItemVisible(page, 'panel open + scroll');
    await page.setViewportSize({ width: 1280, height: 420 });
    await expectFirstItemVisible(page, 'short viewport');
    await page.setViewportSize({ width: 1000, height: 800 });
    await expectFirstItemVisible(page, 'narrow');
    await page.setViewportSize({ width: 1280, height: 800 });
    for (const tab of ['Files', 'Category', 'Story']) {
      await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: tab, exact: true }).click();
      await expectFirstItemVisible(page, `view ${tab}`);
      await page.evaluate(() => window.scrollTo(0, 4000));
      await expectFirstItemVisible(page, `view ${tab} scrolled`);
    }
  });

  test('after clicking rail items and collapsing nodes', async ({ app: page }) => {
    const rail = page.getByRole('navigation', { name: 'Groups' });
    await rail.getByRole('button', { name: /^Group 5/ }).click();
    await expectFirstItemVisible(page, 'after click');
    await rail.locator('summary').first().click();
    await expectFirstItemVisible(page, 'after collapse');
    await rail.locator('summary').first().click();
    await expectFirstItemVisible(page, 'after expand');
    await expect(rail.getByRole('button').first()).toBeVisible();
  });
});

test('switching views shows the new rail from its first item (rail scroll is not carried over)', async ({ app: page }) => {
  await routeStory(page, makeStory(300, { longPaths: true, groups: 40 }));
  await page.goto(STORY);
  await expect(page.getByText(/Reviewed 0 of 300/)).toBeVisible();
  await page.evaluate(() => {
    const rail = document.querySelector('nav.rail')!;
    rail.scrollTop = rail.scrollHeight;
  });
  expect(await page.evaluate(() => document.querySelector('nav.rail')!.scrollTop)).toBeGreaterThan(100);
  for (const tab of ['Files', 'Category', 'Story']) {
    await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: tab, exact: true }).click();
    expect(await page.evaluate(() => document.querySelector('nav.rail')!.scrollTop), `rail scroll after ${tab}`).toBe(0);
    await expectFirstItemVisible(page, `view ${tab}`);
    await page.evaluate(() => {
      const rail = document.querySelector('nav.rail')!;
      rail.scrollTop = rail.scrollHeight;
    });
  }
});
