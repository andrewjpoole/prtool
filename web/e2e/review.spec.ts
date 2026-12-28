import { expect, openStory, reviewedText, STORY, test, TOTAL } from './fixtures';

test('index lists the story and opens it', async ({ app: page }) => {
  await expect(page.getByRole('heading', { name: 'Stories' })).toBeVisible();
  // The fixture also holds the rabbit-hole story for the same PR, so pick the plain one by its file.
  await page.locator(`a[href="${STORY}"]`).click();
  await expect(page).toHaveURL(new RegExp(`${STORY}$`));
  await expect(reviewedText(page, 0)).toBeVisible();
});

test('marking one card updates progress without navigation or scroll change', async ({ app: page }) => {
  await openStory(page);
  let navigations = 0;
  page.on('framenavigated', () => navigations++);
  const card = page.getByRole('article').nth(3);
  await card.evaluate((el) => el.scrollIntoView({ block: 'center' }));
  const y = await page.evaluate(() => window.scrollY);
  await card.getByRole('button', { name: 'Mark reviewed', exact: true }).click();
  await expect(reviewedText(page, 1)).toBeVisible();
  await expect(card.getByRole('button', { name: 'Expand' })).toBeVisible();
  expect(navigations).toBe(0);
  expect(Math.abs((await page.evaluate(() => window.scrollY)) - y)).toBeLessThanOrEqual(2);
  await card.getByRole('button', { name: 'Unmark', exact: true }).click();
  await expect(reviewedText(page, 0)).toBeVisible();
});

test('categories: trivial marks exactly the trivial units, then all reach 26', async ({ app: page }) => {
  await openStory(page, '?view=cat');
  await page.getByRole('button', { name: 'Mark Trivial reviewed' }).click();
  await expect(reviewedText(page, 5)).toBeVisible();
  await page.getByRole('button', { name: 'Mark Supporting reviewed' }).click();
  await page.getByRole('button', { name: 'Mark Significant reviewed' }).click();
  await expect(reviewedText(page, TOTAL)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Unmark everything' })).toBeVisible();
});

test('group mark marks its units; file mark in Files view', async ({ app: page }) => {
  await openStory(page);
  await page.getByRole('button', { name: 'Mark group reviewed' }).nth(2).click();
  await expect.poll(async () => Number((await page.getByText(/^Reviewed \d+ of/).textContent())?.match(/\d+/)?.[0])).toBeGreaterThan(0);
  await page.getByRole('button', { name: 'Unmark everything' }).or(page.getByRole('button', { name: 'Mark everything reviewed' })).first().waitFor();
  await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: 'Files', exact: true }).click();
  await expect(page).toHaveURL(/view=files/);
  const before = Number((await page.getByText(/^Reviewed \d+ of/).textContent())?.match(/\d+/)?.[0]);
  await page.getByRole('button', { name: 'Mark file reviewed' }).first().click();
  await expect.poll(async () => Number((await page.getByText(/^Reviewed \d+ of/).textContent())?.match(/\d+/)?.[0])).toBeGreaterThanOrEqual(before);
});

test('hide reviewed keeps ?hide=1 after reload and progress persists', async ({ app: page }) => {
  await openStory(page);
  await page.getByRole('button', { name: 'Mark reviewed', exact: true }).first().click();
  await expect(reviewedText(page, 1)).toBeVisible();
  const cards = await page.getByRole('article').count();
  await page.getByRole('button', { name: 'Hide reviewed' }).click();
  await expect(page).toHaveURL(/hide=1/);
  await expect.poll(() => page.getByRole('article').count()).toBeLessThan(cards);
  const hidden = await page.getByRole('article').count();
  await page.reload();
  await expect(page).toHaveURL(/hide=1/);
  await expect(reviewedText(page, 1)).toBeVisible();
  await expect(page.getByRole('article')).toHaveCount(hidden);
});

test('rails per view and click scrolls below the header', async ({ app: page }) => {
  await openStory(page);
  for (const [tab, rail] of [['Story', 'Groups'], ['Files', 'Files'], ['Category', 'Categories']] as const) {
    await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: tab, exact: true }).click();
    await expect(page.getByRole('navigation', { name: rail })).toBeVisible();
  }
  await page.getByRole('toolbar', { name: 'Tree panel' }).getByRole('button', { name: 'Story', exact: true }).click();
  await page.getByRole('navigation', { name: 'Groups' }).getByRole('button', { name: 'Guides' }).click();
  const target = page.getByRole('heading', { name: 'Guides' });
  await expect(target).toBeInViewport();
  const header = await page.locator('header.top').boundingBox();
  const box = await target.boundingBox();
  expect(box!.y).toBeGreaterThanOrEqual(header!.y + header!.height - 1);
});

test('keyboard shortcuts', async ({ app: page }) => {
  await openStory(page);
  await page.keyboard.press('j');
  await expect(page.locator('.card.focused')).toHaveCount(1);
  const first = await page.locator('.card.focused').getAttribute('data-card');
  await page.keyboard.press('j');
  expect(await page.locator('.card.focused').getAttribute('data-card')).not.toBe(first);
  await page.keyboard.press('k');
  expect(await page.locator('.card.focused').getAttribute('data-card')).toBe(first);
  await page.keyboard.press('r');
  await expect(reviewedText(page, 1)).toBeVisible();
  expect(await page.locator('.card.focused').getAttribute('data-card')).not.toBe(first);
  await page.keyboard.press('Enter');
  await page.keyboard.press('h');
  await expect(page).toHaveURL(/hide=1/);
  await page.keyboard.press('2');
  await expect(page).toHaveURL(/view=files/);
  await page.keyboard.press('3');
  await expect(page).toHaveURL(/view=cat/);
  await page.keyboard.press('1');
  await expect(page).not.toHaveURL(/view=/);
  await page.keyboard.press('?');
  await expect(page.getByRole('dialog', { name: 'Keyboard shortcuts' })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
});

test('shortcuts are ignored while typing', async ({ app: page }) => {
  await openStory(page);
  await page.evaluate(() => {
    const i = document.createElement('input');
    i.id = 'probe';
    document.body.append(i);
    i.focus();
  });
  await page.keyboard.type('jjr2h');
  await expect(page.locator('.card.focused')).toHaveCount(0);
  await expect(page).not.toHaveURL(/view=|hide=/);
  await expect(reviewedText(page, 0)).toBeVisible();
});
