import type { Page } from '@playwright/test';
import { expect, test } from './fixtures';

// PR stats, against the real server. Numbers are hand-computed from the synthetic fixtures:
// #42: src 316 significant + 6 supporting (one hunk has three changes, two significant and one supporting: it counts as significant) (14 files), tests 152 supporting (7), docs 120 trivial (5; one is a rename). 594 lines in 26 files.
// #43 (docs only): docs 54 supporting + 2 trivial in 4 files. No significant lines.
const S42 = '/s/example-org/example-repo/42/story.json';
const S43 = '/s/example-org/example-repo/43/story.json';

const stats = (page: Page) => page.getByRole('region', { name: 'PR stats' });
const table = (page: Page) => stats(page).getByRole('table');
const cellsOf = async (page: Page, row: string) => (await table(page).getByRole('row').filter({ has: page.getByRole('rowheader', { name: row, exact: true }) }).first().getByRole('cell').allTextContents()).map((t) => t.trim());

test.describe('PR stats', () => {
  test('shows lines per directory and class, files and share, summing to the total row', async ({ app: page }) => {
    await page.goto(S42);
    await expect(table(page)).toBeVisible();
    await expect(table(page).getByRole('columnheader').allTextContents().then((h) => h.map((x) => x.replace(/[▲▼]/g, '').trim()))).resolves.toEqual(['Dir', 'Significant', 'Supporting', 'Trivial', 'Lines', 'Files', 'Share']);
    expect(await cellsOf(page, 'src/')).toEqual(['316', '6', '0', '322', '14', '54%']);
    expect(await cellsOf(page, 'tests/')).toEqual(['0', '152', '0', '152', '7', '26%']);
    expect(await cellsOf(page, 'docs/')).toEqual(['0', '0', '120', '120', '5', '20%']);
    expect(await cellsOf(page, 'Total')).toEqual(['316', '158', '120', '594', '26', '100%']);
    // Largest first.
    expect(await table(page).locator('tbody th').allTextContents()).toEqual(['src/', 'tests/', 'docs/']);
    await expect(stats(page)).toContainText('594 lines changed in 26 files');
    // No Unclassed column when there is nothing unclassed.
    await expect(table(page).getByRole('columnheader', { name: /Unclassed/ })).toHaveCount(0);
  });

  test('sits below the page header and above the changes', async ({ app: page }) => {
    await page.goto(S42);
    const [h, s, c] = await Promise.all([page.locator('header.top').boundingBox(), stats(page).boundingBox(), page.locator('.card').first().boundingBox()]);
    expect(s!.y).toBeGreaterThanOrEqual(h!.y + h!.height - 1);
    expect(c!.y).toBeGreaterThan(s!.y + s!.height - 1);
    // Not on a trail or file page.
    await page.goto('/f/example-org/example-repo/42/story.json?path=src/Widgets/Widget.cs&side=head');
    await expect(page.locator('pre.snippet-code')).toBeVisible();
    await expect(stats(page)).toHaveCount(0);
  });

  test('open by default; collapsing is remembered and keeps the numbers out of view', async ({ app: page }) => {
    await page.goto(S42);
    const btn = stats(page).getByRole('button', { name: /PR stats/ });
    await expect(btn).toHaveAttribute('aria-expanded', 'true');
    await btn.click();
    await expect(btn).toHaveAttribute('aria-expanded', 'false');
    await expect(table(page)).toBeHidden();
    await expect(stats(page)).toContainText('594 lines changed');
    expect(await page.evaluate(() => localStorage.getItem('prtool.stats.open'))).toBe('0');
    await page.reload();
    await expect(stats(page).getByRole('button', { name: /PR stats/ })).toHaveAttribute('aria-expanded', 'false');
    await stats(page).getByRole('button', { name: /PR stats/ }).click();
    await expect(table(page)).toBeVisible();
    expect(await page.evaluate(() => localStorage.getItem('prtool.stats.open'))).toBe('1');
  });

  test('the depth select splits directories and is remembered', async ({ app: page }) => {
    await page.goto(S42);
    const sel = stats(page).getByLabel('Depth');
    await expect(sel).toHaveValue('1');
    await sel.selectOption('2');
    const dirs = await table(page).locator('tbody th').allTextContents();
    expect(dirs.length).toBeGreaterThan(3);
    expect(dirs.some((d) => d.startsWith('src/'))).toBe(true);
    // Splitting a directory never changes the totals.
    expect(await cellsOf(page, 'Total')).toEqual(['316', '158', '120', '594', '26', '100%']);
    await page.reload();
    await expect(stats(page).getByLabel('Depth')).toHaveValue('2');
    await stats(page).getByLabel('Depth').selectOption('1');
    expect(await table(page).locator('tbody th').allTextContents()).toEqual(['src/', 'tests/', 'docs/']);
  });

  test('columns sort, and the sorted column is announced', async ({ app: page }) => {
    await page.goto(S42);
    await table(page).getByRole('button', { name: /^Dir/ }).click();
    expect(await table(page).locator('tbody th').allTextContents()).toEqual(['docs/', 'src/', 'tests/']);
    await expect(table(page).getByRole('columnheader', { name: /Dir/ })).toHaveAttribute('aria-sort', 'ascending');
    await table(page).getByRole('button', { name: /Trivial/ }).click();
    expect((await table(page).locator('tbody th').allTextContents())[0]).toBe('docs/');
    await table(page).getByRole('button', { name: /Files/ }).click();
    expect((await table(page).locator('tbody th').allTextContents())[0]).toBe('src/');
  });

  test('a docs-only PR (no significant lines) works', async ({ app: page }) => {
    await page.goto(S43);
    await expect(table(page)).toBeVisible();
    expect(await cellsOf(page, 'docs/')).toEqual(['0', '54', '2', '56', '4', '100%']);
    expect(await cellsOf(page, 'Total')).toEqual(['0', '54', '2', '56', '4', '100%']);
    await expect(table(page).getByRole('columnheader', { name: /Significant/ })).toBeVisible();
  });

  test('lines no classed change covers appear in an Unclassed column, only then', async ({ app: page }) => {
    await page.route('**/api/story/example-org/example-repo/43/story.json', async (route) => {
      const res = await route.fetch();
      const body = (await res.json()) as { changes: { class?: string }[] };
      delete body.changes[0]!.class;
      await route.fulfill({ response: res, json: body });
    });
    await page.goto(S43);
    await expect(table(page).getByRole('columnheader', { name: /Unclassed/ })).toBeVisible();
    const total = await cellsOf(page, 'Total');
    expect(total).toHaveLength(7);
    expect(total.at(-3)).toBe('56');
    expect(Number(total[3])).toBeGreaterThan(0);
  });

  test('is a real table: scoped headers, right-aligned tabular numbers, class names in text, nothing by colour alone', async ({ app: page }) => {
    await page.goto(S42);
    for (const h of await table(page).locator('thead th').all()) await expect(h).toHaveAttribute('scope', 'col');
    for (const h of await table(page).locator('tbody th, tfoot th').all()) await expect(h).toHaveAttribute('scope', 'row');
    const num = table(page).locator('tbody tr').first().getByRole('cell').first();
    expect(await num.evaluate((e) => getComputedStyle(e).textAlign)).toBe('right');
    expect(await num.evaluate((e) => getComputedStyle(e).fontVariantNumeric)).toContain('tabular-nums');
    await expect(table(page).locator('.stats-chip').first()).toHaveAttribute('aria-hidden', 'true');
    await expect(stats(page).getByRole('button', { name: /PR stats/ })).toHaveAttribute('aria-controls', /.+/);
    await expect(table(page).locator('caption')).toHaveCount(1);
    // The bar is decoration: the percentage is text.
    await expect(table(page).locator('.stats-bar').first()).toHaveAttribute('aria-hidden', 'true');
  });

  for (const scheme of ['light', 'dark'] as const) {
    test(`screenshot (${scheme})`, async ({ app: page }) => {
      await page.emulateMedia({ colorScheme: scheme });
      await page.goto(S42);
      await expect(table(page)).toBeVisible();
      await stats(page).screenshot({ path: `test-results/stats-${scheme}.png` });
      await stats(page).getByLabel('Depth').selectOption('2');
      await stats(page).screenshot({ path: `test-results/stats-depth2-${scheme}.png` });
    });
  }
});
