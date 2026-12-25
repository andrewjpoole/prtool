import { expect, openStory, reviewedText, STORY, test } from './fixtures';

const XSS = '<img src=x onerror=window.__pwned=1> [x](javascript:alert(1))';

test('untrusted text is shown literally', async ({ app: page }) => {
  await page.route('**/api/story/**', async (route) => {
    const res = await route.fetch();
    const j = await res.json();
    j.pr.title = XSS;
    j.changes[0].reason = XSS;
    j.units[0].text = `@@ -1 +1 @@\n+${XSS}`;
    await route.fulfill({ response: res, json: j });
  });
  await openStory(page);
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(XSS);
  await expect(page.getByText(XSS).first()).toBeVisible();
  expect(await page.locator('.reason').first().textContent()).toContain('<img src=x onerror=window.__pwned=1>');
  expect(await page.evaluate(() => (window as unknown as { __pwned?: number }).__pwned)).toBeUndefined();
  expect(await page.locator('a[href^="javascript:" i]').count()).toBe(0);
  expect(await page.locator('main img, header img').count()).toBe(0);
});

test.describe('errors', () => {
  test.use({ tolerateResourceErrors: true });

  test('422 shows violations', async ({ app: page }) => {
    await page.route('**/api/story/**', (r) => r.fulfill({ status: 422, json: { error: 'invalid', violations: ['first problem', 'second problem'] } }));
    await page.goto(STORY);
    await expect(page.getByRole('heading', { name: 'This story does not validate' })).toBeVisible();
    await expect(page.getByText('first problem')).toBeVisible();
    await expect(page.getByText('second problem')).toBeVisible();
  });

  test('404 is explained', async ({ app: page }) => {
    await page.goto('/s/example-org/example-repo/999/story.json');
    await expect(page.getByRole('heading', { name: 'Story not found' })).toBeVisible();
  });

  test('a failing save rolls back and shows the banner', async ({ app: page }) => {
    await openStory(page);
    await page.route('**/api/review/**', (r) => r.fulfill({ status: 500, json: { error: 'internal', message: 'boom' } }));
    await page.getByRole('button', { name: 'Mark reviewed', exact: true }).first().click();
    await expect(page.getByRole('alert')).toContainText('Could not save');
    await expect(reviewedText(page, 0)).toBeVisible();
    await page.getByRole('button', { name: 'Dismiss' }).click();
    await expect(page.getByRole('alert')).toHaveCount(0);
  });
});

test('stale banner text is shown when stale', async ({ app: page }) => {
  await page.route('**/api/story/**', async (route) => {
    const res = await route.fetch();
    const j = await res.json();
    j.stale = true;
    await route.fulfill({ response: res, json: j });
  });
  await openStory(page);
  await expect(page.getByText(/Saved review progress is for a different version/)).toBeVisible();
});
