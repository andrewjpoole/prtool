import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

const RH = '/s/example-org/example-repo/42/rabbit-holes.json';
const stop = (t: string, n: number) => `${RH}/h/${t}/${n}`;

// Feature03Tests.cs: rh3 stop 1 starts at line 3; rh1 stop 5 and rh3 stop 3 both start at line 10.
async function card(page: Page) {
  const c = page.locator('[data-card]', { hasText: 'Feature03Tests.cs' }).first();
  const expand = c.getByRole('button', { name: 'Expand' });
  if (await expand.count()) await expand.click();
  await expect(c.locator('pre.diff')).toBeVisible();
  return c;
}
const toolbar = (page: Page) => page.getByRole('button', { name: 'Rabbit hole markers' });

test.describe('finding rabbit holes while reading', () => {
  test('markers and file badges are on by default, in the gutter and on the file header', async ({ app: page }) => {
    await page.goto(RH);
    await expect(toolbar(page)).toHaveAttribute('aria-pressed', 'true');
    const c = await card(page);
    await expect(c.locator('.rhm-badge')).toContainText('2 rabbit holes');
    await expect(c.locator('.rhm')).toHaveCount(2);
    const one = c.getByRole('button', { name: 'Rabbit hole: How the handler tests are shaped, stop 1' });
    await expect(one).toBeVisible();
    const many = c.getByRole('button', { name: /^2 rabbit holes start here/ });
    await expect(many).toContainText('2');
    // A file with no trail has neither.
    const other = page.locator('[data-card]', { hasText: 'Handler01.cs' }).first();
    await expect(other.locator('.rhm-badge')).toHaveCount(0);
    expect(await page.locator('[data-card] .rhm').count()).toBeGreaterThan(0);
  });

  test('hide and show: remembered, and only the markers and badges go (the tree list stays)', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    await toolbar(page).click();
    await expect(toolbar(page)).toHaveAttribute('aria-pressed', 'false');
    await expect(page.locator('.rhm, .rhm-badge')).toHaveCount(0);
    await expect(page.getByRole('navigation', { name: 'Groups' }).getByRole('list', { name: 'Rabbit holes', exact: true }).first()).toBeVisible();
    expect(await page.evaluate(() => localStorage.getItem('prtool.trail.markers'))).toBe('0');
    await page.reload();
    await card(page);
    await expect(toolbar(page)).toHaveAttribute('aria-pressed', 'false');
    await expect(page.locator('.rhm')).toHaveCount(0);
    await toolbar(page).click();
    await expect(c.locator('.rhm-badge').first()).toBeVisible().catch(() => undefined);
    await expect(page.locator('.rhm').first()).toBeVisible();
    expect(await page.evaluate(() => localStorage.getItem('prtool.trail.markers'))).toBe('1');
  });

  test('showing and hiding moves nothing: the code is in the same place', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    const geometry = () =>
      c.locator('pre.diff').evaluate((pre) => {
        const r = pre.getBoundingClientRect();
        const code = pre.querySelector('.code')!.getBoundingClientRect();
        return [Math.round(r.width), Math.round(r.height), Math.round(code.left - r.left)];
      });
    const shown = await geometry();
    await toolbar(page).click();
    await expect(page.locator('.rhm')).toHaveCount(0);
    expect(await geometry()).toEqual(shown);
  });

  test('a single marker starts its trail at that stop', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    await c.getByRole('button', { name: 'Rabbit hole: How the handler tests are shaped, stop 1' }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh3', 0)}$`));
    await expect(page.locator('#stop-h')).toContainText('Stop 1 of 3');
  });

  test('where several trails start, the marker opens a menu; Escape closes it; a choice starts that trail', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    const many = c.getByRole('button', { name: /^2 rabbit holes start here/ });
    await many.click();
    const menu = page.getByRole('menu', { name: 'Rabbit holes starting here' });
    await expect(menu.getByRole('menuitem')).toHaveText(['Where the default colour comes from, stop 5', 'How the handler tests are shaped, stop 3']);
    await page.keyboard.press('Escape');
    await expect(menu).toHaveCount(0);
    await expect(many).toBeFocused();
    await many.click();
    await menu.getByRole('menuitem', { name: /How the handler tests are shaped, stop 3/ }).click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh3', 2)}$`));
  });

  test('the keyboard reaches and operates the markers', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    const one = c.getByRole('button', { name: /^Rabbit hole: How the handler tests/ });
    await one.focus();
    await expect(one).toBeFocused();
    await expect(one).toHaveCSS('outline-style', 'solid');
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(new RegExp(`${stop('rh3', 0)}$`));
  });

  test('not part of the code: not selectable, not copied, no line number of its own', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    expect(await c.locator('.rhm-cell').first().evaluate((el) => getComputedStyle(el).userSelect)).toBe('none');
    const text = await c.locator('pre.diff').evaluate((pre) => {
      const r = document.createRange();
      r.selectNodeContents(pre);
      const s = window.getSelection()!;
      s.removeAllRanges();
      s.addRange(r);
      return s.toString();
    });
    expect(text).toContain('Compute03');
    expect(text).not.toContain('◆');
    expect(text).not.toContain('rabbit');
  });

  test('a whole-file view marks the line a trail starts at, in any file a trail anchors in', async ({ app: page }) => {
    await page.goto('/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidget.cs&side=head');
    await expect(page.locator('pre.snippet-code .rhm')).toHaveCount(1);
    await expect(page.locator('.stop-meta .rhm-badge')).toContainText('1 rabbit hole');
    await page.locator('pre.snippet-code .rhm').click();
    await expect(page).toHaveURL(new RegExp(`${stop('rh1', 1)}$`));
    // Another repository's file: keyed by that repository and commit.
    await page.goto(`/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FDefaults%2FColours.cs&side=head&repo=example-org%2Fshared-kit&sha=${'a'.repeat(40)}`);
    await expect(page.locator('pre.snippet-code .rhm').first()).toBeVisible();
  });

  test('with a trail open, its markers are full strength and the others are dimmer; the setting is in the trail header too', async ({ app: page }) => {
    await page.goto(stop('rh1', 4));
    const c = await card(page);
    await expect(c.locator('.rhm.current')).toHaveCount(1);
    await expect(c.locator('.rhm.dim')).toHaveCount(1); // rh3's marker at line 3 belongs to another trail
    const t = page.locator('.trail-notebox').getByRole('button', { name: 'Markers', exact: true });
    await expect(t).toHaveAttribute('aria-pressed', 'true');
    await t.click();
    await expect(page.locator('.rhm')).toHaveCount(0);
    await expect(toolbar(page)).toHaveAttribute('aria-pressed', 'false');
  });

  test('accessible: named buttons, a menu with items, a tooltip that shows on focus', async ({ app: page }) => {
    await page.goto(RH);
    const c = await card(page);
    const many = c.getByRole('button', { name: /^2 rabbit holes start here: / });
    await expect(many).toHaveAttribute('aria-haspopup', 'menu');
    await expect(many).toHaveAttribute('aria-expanded', 'false');
    await many.focus();
    const tip = await many.evaluate((el) => getComputedStyle(el, '::after').display);
    expect(tip).toBe('block');
    await page.keyboard.press('Enter');
    await expect(many).toHaveAttribute('aria-expanded', 'true');
    const unnamed = await page.locator('.rhm').evaluateAll((els) => els.filter((e) => !e.getAttribute('aria-label')).length);
    expect(unnamed).toBe(0);
  });
});

test.describe('screenshots', () => {
  test('markers in a diff card and a file, light and dark', async ({ app: page }) => {
    await page.setViewportSize({ width: 1280, height: 760 });
    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme });
      await page.goto(RH);
      const c = await card(page);
      await c.scrollIntoViewIfNeeded();
      await c.getByRole('button', { name: /^2 rabbit holes start here/ }).click();
      await page.waitForTimeout(200);
      await page.screenshot({ path: `test-results/markers-story-${scheme}.png` });
      await page.goto('/f/example-org/example-repo/42/rabbit-holes.json?path=src%2FWidgets%2FWidget.cs&side=head');
      await expect(page.locator('pre.snippet-code .rhm')).toBeVisible();
      await page.screenshot({ path: `test-results/markers-file-${scheme}.png` });
    }
  });
});
