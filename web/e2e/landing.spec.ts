import type { Page, Route } from '@playwright/test';
import { expect, test } from './fixtures';

// The landing page: how to add a story, and removing a PR. The route is real; failures are mocked.
const NAME = 'example-org/example-repo#43';
const row = (page: Page, name = NAME) => page.locator('li.pr-row', { hasText: name });
const removeBtn = (page: Page, name = NAME) => page.getByRole('button', { name: `Remove ${name}` });
const dialog = (page: Page) => page.getByRole('dialog');
const del = (page: Page) => dialog(page).getByRole('button', { name: 'Delete', exact: true });
const input = (page: Page) => dialog(page).getByLabel(/Type .* to confirm/);

test.describe('landing page', () => {
  test('explains how to add a story, with copyable commands, and says nothing untrue', async ({ app: page }) => {
    await page.context().grantPermissions(['clipboard-read', 'clipboard-write']);
    const help = page.locator('details.add-story');
    await expect(help).toHaveAttribute('open', '');
    await expect(help).toContainText('prompts/retro-author.md');
    await expect(help).toContainText('prompts/README.md');
    await expect(help.locator('pre').first()).toHaveText('prtool fetch owner/repo#123');
    await help.getByRole('button', { name: 'Copy: Fetch command' }).click();
    await expect(help).toContainText('Copied.');
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('prtool fetch owner/repo#123');
    await help.locator('summary').click();
    await expect(help.getByRole('button', { name: /Copy/ }).first()).toBeHidden();
    // The existing list and deep links are intact.
    await expect(page.locator('a[href="/s/example-org/example-repo/42/story.json"]')).toBeVisible();
    await expect(removeBtn(page, 'example-org/example-repo#42')).toBeVisible();
  });

  test('Remove opens a modal: Escape and Cancel keep everything, focus returns to the button', async ({ app: page }) => {
    await removeBtn(page).focus();
    await removeBtn(page).press('Enter');
    await expect(dialog(page)).toBeVisible();
    await expect(dialog(page)).toContainText('the fetched snapshot');
    await expect(dialog(page)).toContainText('its stories');
    await expect(dialog(page)).toContainText('your review marks');
    await expect(dialog(page)).toContainText('This cannot be undone');
    await expect(dialog(page)).toContainText('fetch it again and make a new story');
    await expect(dialog(page).getByRole('heading')).toHaveText(`Delete ${NAME}?`);
    await expect(del(page)).toBeDisabled();
    await page.keyboard.press('Escape');
    await expect(dialog(page)).toHaveCount(0);
    await expect(removeBtn(page)).toBeFocused();
    await removeBtn(page).click();
    await dialog(page).getByRole('button', { name: 'Cancel' }).click();
    await expect(dialog(page)).toHaveCount(0);
    await expect(row(page)).toBeVisible();
  });

  test('Delete needs the exact name; focus stays inside the dialog', async ({ app: page }) => {
    await removeBtn(page).click();
    await expect(input(page)).toBeFocused();
    for (const wrong of ['example-org/example-repo', 'example-org/example-repo#4', 'Example-org/example-repo#43', 'example-org/example-repo#42']) {
      await input(page).fill(wrong);
      await expect(del(page)).toBeDisabled();
    }
    await input(page).fill(NAME);
    await expect(del(page)).toBeEnabled();
    for (let i = 0; i < 8; i++) {
      await page.keyboard.press('Tab');
      // Inside the dialog, or out in the browser itself (body); never on the page behind.
      expect(await page.evaluate(() => !document.activeElement || document.activeElement === document.body || !!document.activeElement.closest('dialog'))).toBe(true);
    }
  });

  test('a confirmed Delete (route mocked) posts the confirmation, removes the row, announces and refocuses', async ({ app: page }) => {
    let seen: unknown;
    let removed = false;
    await page.route('**/api/stories', async (r) => {
      const res = await r.fetch();
      const body = (await res.json()) as { stories: { number: number }[] };
      if (removed) body.stories = body.stories.filter((x) => x.number !== 43);
      await r.fulfill({ response: res, json: body });
    });
    await page.route('**/api/pr/**/remove', async (r) => {
      seen = { m: r.request().method(), u: new URL(r.request().url()).pathname, b: r.request().postDataJSON() };
      removed = true;
      await r.fulfill({ status: 200, json: { removed: { snapshot: true, stories: 1, reviews: true } } });
    });
    await removeBtn(page).click();
    await input(page).fill(` ${NAME} `);
    await del(page).click();
    await expect(dialog(page)).toHaveCount(0);
    await expect(row(page)).toHaveCount(0);
    expect(seen).toEqual({ m: 'POST', u: '/api/pr/example-org/example-repo/43/remove', b: { confirm: NAME } });
    await expect(page.getByRole('status').filter({ hasText: `Deleted ${NAME}.` })).toBeAttached();
    await expect(page.getByRole('heading', { name: 'Stories' })).toBeFocused();
    await expect(row(page, 'example-org/example-repo#42')).toBeVisible();
  });

  test.describe('refusals and failures', () => {
  test.use({ tolerateResourceErrors: true });
  const mock = (page: Page, handler: (r: Route) => Promise<void>) => page.route('**/api/pr/**/remove', handler);
  const attempt = async (page: Page) => {
    await removeBtn(page).click();
    await input(page).fill(NAME);
    await del(page).click();
  };

  test('404 is treated as already gone', async ({ app: page }) => {
    await mock(page, (r) => r.fulfill({ status: 404, json: { status: 'not-found' } }));
    await attempt(page);
    await expect(dialog(page)).toHaveCount(0);
    await expect(page.getByRole('status').filter({ hasText: 'already gone' })).toBeAttached();
  });

  for (const [status, text] of [[409, 'did not accept'], [500, 'error (500)'], [400, 'invalid'], [403, 'Access refused']] as const) {
    test(`${status} shows a clear message and keeps the dialog and the row`, async ({ app: page }) => {
      await mock(page, (r) => r.fulfill({ status, json: { error: 'x' } }));
      await attempt(page);
      await expect(dialog(page).getByRole('alert')).toContainText(text);
      await expect(del(page)).toBeEnabled();
      await dialog(page).getByRole('button', { name: 'Cancel' }).click();
      await expect(row(page)).toBeVisible();
    });
  }

  test('offline shows a message and nothing is removed', async ({ app: page }) => {
    await mock(page, (r) => r.abort('failed'));
    await attempt(page);
    await expect(dialog(page).getByRole('alert')).toContainText('Could not reach the server');
    await expect(row(page)).toBeVisible();
  });

  });

  for (const scheme of ['light', 'dark'] as const) {
    test(`screenshots (${scheme})`, async ({ app: page }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await page.screenshot({ path: `test-results/landing-${scheme}.png` });
      await page.locator('details.add-story').screenshot({ path: `test-results/landing-help-${scheme}.png` });
      await removeBtn(page).click();
      await input(page).fill('example-org/exam');
      await page.screenshot({ path: `test-results/landing-dialog-${scheme}.png` });
    });
  }
});
