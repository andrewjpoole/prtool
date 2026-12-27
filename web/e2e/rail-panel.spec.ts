import { expect, openStory, STORY, test } from './fixtures';

const rail = (page: import('@playwright/test').Page) => page.getByRole('navigation', { name: 'Groups' });
const sep = (page: import('@playwright/test').Page) => page.getByRole('separator', { name: 'Resize tree panel' });

async function width(page: import('@playwright/test').Page) {
  return Math.round((await page.locator('.rail-wrap').boundingBox())!.width);
}

test('toggle button and b key hide and show the tree; main uses the full width', async ({ app: page }) => {
  await openStory(page);
  const mainBefore = (await page.locator('main.main').boundingBox())!.width;
  await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: 'Hide tree' }).click();
  await expect(rail(page)).toHaveCount(0);
  expect((await page.locator('main.main').boundingBox())!.width).toBeGreaterThan(mainBefore + 250);
  await page.getByRole('button', { name: 'Expand tree panel' }).click();
  await expect(rail(page)).toBeVisible();
  await page.keyboard.press('b');
  await expect(rail(page)).toHaveCount(0);
  await page.keyboard.press('b');
  await expect(rail(page)).toBeVisible();
});

test('drag resizes within limits, keyboard steps, double-click resets', async ({ app: page }) => {
  await openStory(page);
  expect(await width(page)).toBe(320);
  const box = (await sep(page).boundingBox())!;
  const x = box.x + box.width / 2;
  const y = box.y + 200;
  await page.mouse.move(x, y);
  await page.mouse.down();
  await page.mouse.move(x + 100, y, { steps: 4 });
  expect(await page.evaluate(() => getSelection()?.toString())).toBe('');
  await page.mouse.up();
  expect(await width(page)).toBe(420);
  await expect(sep(page)).toHaveAttribute('aria-valuenow', '420');
  // limits
  await page.mouse.move(x + 100, y);
  await page.mouse.down();
  await page.mouse.move(2, y, { steps: 4 });
  await page.mouse.up();
  expect(await width(page)).toBe(200);
  const b2 = (await sep(page).boundingBox())!;
  await page.mouse.move(b2.x + 2, y);
  await page.mouse.down();
  await page.mouse.move(1270, y, { steps: 4 });
  await page.mouse.up();
  expect(await width(page)).toBe(700);
  await expect(sep(page)).toHaveAttribute('aria-valuemax', '700');
  await expect(sep(page)).toHaveAttribute('aria-valuemin', '200');
  // keyboard
  await sep(page).focus();
  await page.keyboard.press('ArrowLeft');
  expect(await width(page)).toBe(684);
  await page.keyboard.press('Home');
  expect(await width(page)).toBe(200);
  await page.keyboard.press('ArrowRight');
  expect(await width(page)).toBe(216);
  await page.keyboard.press('End');
  expect(await width(page)).toBe(700);
  await sep(page).dblclick();
  expect(await width(page)).toBe(320);
});

test('collapsed state and width persist across reload; garbage storage is ignored', async ({ app: page }) => {
  await openStory(page);
  await sep(page).focus();
  await page.keyboard.press('ArrowRight');
  await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: 'Hide tree' }).click();
  await page.reload();
  await expect(page.getByRole('button', { name: 'Expand tree panel' })).toBeVisible();
  await page.getByRole('button', { name: 'Expand tree panel' }).click();
  expect(await width(page)).toBe(336);
  await page.evaluate(() => {
    localStorage.setItem('prtool.rail.width', 'banana');
    localStorage.setItem('prtool.rail.collapsed', '{"x":1}');
  });
  await page.reload();
  await expect(rail(page)).toBeVisible();
  expect(await width(page)).toBe(320);
  expect(await page.evaluate(() => Object.keys(localStorage).sort())).toEqual(['prtool.rail.collapsed', 'prtool.rail.width']);
});

test('a narrow viewport starts collapsed', async ({ app: page }) => {
  await page.setViewportSize({ width: 800, height: 700 });
  await openStory(page);
  await expect(rail(page)).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Expand tree panel' })).toBeVisible();
});

test('rail targets still land below the header in both states', async ({ app: page }) => {
  await openStory(page);
  const check = async () => {
    const h = (await page.locator('header.top').boundingBox())!;
    const t = (await page.getByRole('heading', { name: 'Guides' }).boundingBox())!;
    expect(t.y).toBeGreaterThanOrEqual(h.y + h.height - 1);
  };
  await rail(page).getByRole('button', { name: 'Guides' }).click();
  await expect(page.getByRole('heading', { name: 'Guides' })).toBeInViewport();
  await check();
  await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: 'Hide tree' }).click();
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.getByRole('button', { name: 'Expand tree panel' }).click();
  await page.evaluate(() => window.scrollTo(0, 0));
  await rail(page).getByRole('button', { name: 'Guides' }).click();
  await check();
  // with the tree hidden, the main pane's own anchors still clear the header: j then scroll into view
  await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: 'Hide tree' }).click();
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.keyboard.press('j');
  await page.keyboard.press('j');
  const h = (await page.locator('header.top').boundingBox())!;
  const c = (await page.locator('.card.focused').boundingBox())!;
  expect(c.y).toBeGreaterThanOrEqual(h.y + h.height - 1);
});

test('long rail paths truncate with a tooltip and keep their counts visible', async ({ app: page }) => {
  await openStory(page, '?view=files');
  const link = rail(page).page().getByRole('navigation', { name: 'Files' }).getByRole('button').first();
  await expect(link).toHaveAttribute('title', /.+/);
  const counts = page.getByRole('navigation', { name: 'Files' }).locator('.n').first();
  await expect(counts).toBeVisible();
  void STORY;
});
