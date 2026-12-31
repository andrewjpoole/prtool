import { expect, test } from './fixtures';

test.describe('Open in GitHub', () => {
  test('is a safe external link in the header, and does not navigate this tab', async ({ app: page }) => {
    await page.goto('/s/example-org/example-repo/42/story.json');
    const a = page.getByRole('link', { name: 'Open in GitHub (opens in a new tab)' });
    await expect(a).toBeVisible();
    await expect(a).toHaveAttribute('href', 'https://github.com/example-org/example-repo/pull/42');
    await expect(a).toHaveAttribute('target', '_blank');
    await expect(a).toHaveAttribute('rel', 'noopener noreferrer');
    await expect(a).toContainText('Open in GitHub');
    await expect(a.locator('[aria-hidden="true"]')).toHaveText('↗');
    const before = page.url();
    const header = await page.locator('header.top').boundingBox();
    // Keep the click inside the browser: the new tab's request goes nowhere.
    await page.context().route('https://github.com/**', (r) => r.abort());
    const popup = page.waitForEvent('popup');
    await a.click();
    (await popup).close().catch(() => undefined);
    expect(page.url()).toBe(before);
    expect(header!.height).toBeLessThan(200);
    await a.focus();
    await expect(a).toBeFocused();
  });

  test('is built from the route data, never from story text', async ({ app: page }) => {
    await page.route('**/api/story/example-org/example-repo/43/story.json', async (route) => {
      const res = await route.fetch();
      const body = (await res.json()) as { pr: { owner: string; title: string; body: string } };
      body.pr.body = '[x](https://evil.example/)';
      body.pr.owner = '../evil';
      await route.fulfill({ response: res, json: body });
    });
    await page.goto('/s/example-org/example-repo/43/story.json');
    await expect(page.locator('header.top h1')).toBeVisible();
    await expect(page.locator('a.gh-btn')).toHaveCount(0);
  });

  test('is on the file page too (shared header), and stays on one line on a narrow window', async ({ app: page }) => {
    await page.setViewportSize({ width: 420, height: 800 });
    await page.goto('/s/example-org/example-repo/42/story.json');
    const a = page.locator('a.gh-btn');
    await expect(a).toBeVisible();
    const box = await a.boundingBox();
    expect(box!.x + box!.width).toBeLessThanOrEqual(420);
    expect(box!.height).toBeLessThan(40);
    await page.goto('/f/example-org/example-repo/42/story.json?path=src/Widgets/Widget.cs&side=head');
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    await expect(page.locator('a.gh-btn')).toHaveAttribute('href', 'https://github.com/example-org/example-repo/pull/42');
  });

  for (const scheme of ['light', 'dark'] as const) {
    test(`screenshot (${scheme})`, async ({ app: page }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await page.goto('/s/example-org/example-repo/42/story.json');
      await expect(page.locator('a.gh-btn')).toBeVisible();
      await page.locator('header.top').screenshot({ path: `test-results/github-link-${scheme}.png` });
    });
  }
});
