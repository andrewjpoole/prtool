import type { Locator, Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { expect, openStory, reviewedText, STORY, test } from './fixtures';
import { dataRoot } from './global-setup';

const toggle = (p: Page) => p.getByRole('button', { name: /^Edit groups/ });
const draft = (p: Page) => p.getByRole('region', { name: 'Draft edits' });
const apply = (p: Page) => p.getByRole('button', { name: /^Apply \d+ edits?$/ });
const section = (p: Page, title: string): Locator => p.locator('section.group', { has: p.getByRole('heading', { name: title, exact: true }) });
const dialog = (p: Page) => p.getByRole('dialog');

async function menu(p: Page, title: string, item: string) {
  await section(p, title).getByRole('button', { name: `Group actions for ${title}` }).click();
  await p.getByRole('menuitem', { name: item }).click();
}

async function addToDraft(p: Page) {
  await dialog(p).getByRole('button', { name: 'Add to draft' }).click();
  await expect(dialog(p)).toHaveCount(0);
  await settled(p);
}

/** The preview for the queued edits has been fetched and shown (or refused). */
async function settled(p: Page) {
  await expect(draft(p).getByText('Updating preview…')).toHaveCount(0);
}

async function applyAndWait(p: Page, file = 'story.edit-1.json') {
  await settled(p);
  await apply(p).click();
  await expect(p).toHaveURL(new RegExp(`/${file.replace('.', '\\.')}`));
  await expect(p.getByText(/Reviewed \d+ of 26/)).toBeVisible();
}

test.beforeEach(async ({ app: page }) => {
  await openStory(page);
});

test('edit controls exist only in edit mode; e toggles it', async ({ app: page }) => {
  await expect(page.getByRole('button', { name: /^Group actions for/ })).toHaveCount(0);
  await expect(page.getByRole('checkbox')).toHaveCount(0);
  await expect(draft(page)).toHaveCount(0);
  await toggle(page).click();
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('button', { name: 'Group actions for Guides' })).toBeVisible();
  await expect(page.getByRole('checkbox').first()).toBeVisible();
  await expect(draft(page)).toBeVisible();
  await page.keyboard.press('e');
  await expect(page.getByRole('checkbox')).toHaveCount(0);
  await expect(draft(page)).toHaveCount(0);
  await page.keyboard.press('e');
  await expect(draft(page)).toBeVisible();
});

test('rename a group, apply, land on the edited file with notice and carried-over progress', async ({ app: page }) => {
  await page.getByRole('button', { name: 'Mark reviewed', exact: true }).first().click();
  await expect(reviewedText(page, 1)).toBeVisible();
  await toggle(page).click();
  await menu(page, 'Guides', 'Rename…');
  await expect(dialog(page)).toBeVisible();
  await dialog(page).getByLabel('Title').fill('Guides and docs');
  await addToDraft(page);
  await expect(draft(page).getByText('Update "Guides": rename to "Guides and docs"')).toBeVisible();
  // the preview shows it before anything is saved
  await expect(page.getByRole('heading', { name: 'Guides and docs' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Guides', exact: true })).toHaveCount(0);
  await expect(page.getByText(/^Previewing 1 edit — not saved/)).toBeVisible();
  expect(fs.globSync('**/*.edit-*.json', { cwd: path.join(dataRoot(), 'stories') })).toEqual([]);
  await expect(draft(page).getByText('Edits apply when you press Apply; the result opens as a new story file.')).toBeVisible();
  await applyAndWait(page);
  await expect.poll(() => new URL(page.url()).search).toBe('');
  await expect(page.getByRole('heading', { name: 'Guides and docs' })).toBeVisible();
  await expect(page.getByText('Saved as story.edit-1.json; your review progress carried over.')).toBeVisible();
  await expect(reviewedText(page, 1)).toBeVisible();
  // edit mode is off again
  await expect(page.getByRole('button', { name: /^Group actions for/ })).toHaveCount(0);
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'false');
});

const headings = (p: Page) => p.locator('section.group > .section-head h2, section.group > .section-head h3').allTextContents();
const railNames = (p: Page) => p.getByRole('navigation', { name: 'Groups' }).getByRole('button').allTextContents();
const cardCounts = async (p: Page, titles: string[]) => Promise.all(titles.map((t) => section(p, t).getByRole('article').count()));

test('merge then move up: the tree and cards reflect both before Apply, and Apply shows the same', async ({ app: page }) => {
  await toggle(page).click();
  await menu(page, 'Guides', 'Merge into…');
  await dialog(page).getByLabel('Merge into').selectOption({ label: 'Handlers' });
  await addToDraft(page);
  await expect(draft(page).getByText('Merge "Guides" into "Handlers"')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Guides', exact: true })).toHaveCount(0);
  await menu(page, 'Tests for the handlers', 'Move up');
  await settled(page);
  await expect(draft(page).getByRole('listitem')).toHaveCount(2);
  const order = (await headings(page)).filter((t) => ['Harden widget creation', 'Handlers', 'Tests for the handlers'].includes(t));
  expect(order).toEqual(['Harden widget creation', 'Tests for the handlers', 'Handlers']);
  const rail = (await railNames(page)).map((t) => t.trim());
  expect(rail.indexOf('Tests for the handlers')).toBeLessThan(rail.indexOf('Handlers'));
  expect(rail).not.toContain('Guides');
  const titles = ['Harden widget creation', 'Tests for the handlers', 'Handlers'];
  const preview = await cardCounts(page, titles);
  expect(preview[2]).toBe(12 + 4);
  const previewHeadings = await headings(page);

  await applyAndWait(page);
  expect(await headings(page)).toEqual(previewHeadings);
  expect(await cardCounts(page, titles)).toEqual(preview);
});

test('select cards and move them to another group', async ({ app: page }) => {
  await toggle(page).click();
  const guides = section(page, 'Guides');
  const handlers0 = await section(page, 'Handlers').getByRole('article').count();
  const guides0 = await guides.getByRole('article').count();
  await guides.getByRole('checkbox').nth(0).check();
  await guides.getByRole('checkbox').nth(1).check();
  await expect(page.getByText('2 selected')).toBeVisible();
  await page.getByRole('button', { name: 'Move to group…' }).click();
  await dialog(page).getByLabel('Move to').selectOption({ label: 'Handlers' });
  await addToDraft(page);
  await expect(page.getByText('2 selected')).toHaveCount(0);
  await expect(draft(page).getByText('Move 2 changes to "Handlers"')).toBeVisible();
  // previewed
  await expect(section(page, 'Handlers').getByRole('article')).toHaveCount(handlers0 + 2);
  await expect(section(page, 'Guides').getByRole('article')).toHaveCount(guides0 - 2);
  await expect(page.getByText('edited in draft').first()).toBeVisible();
  await applyAndWait(page);
  expect(await section(page, 'Handlers').getByRole('article').count()).toBe(handlers0 + 2);
  expect(await section(page, 'Guides').getByRole('article').count()).toBe(guides0 - 2);
  await expect(page.getByText('edited in draft')).toHaveCount(0);
});

test('reclassify one card and a selection (the class select shows the pending class), then create a group', async ({ app: page }) => {
  await toggle(page).click();
  const guides = section(page, 'Guides');
  const classOf = (i: number) => guides.getByRole('combobox', { name: /^Class of the change/ }).nth(i);
  await classOf(2).selectOption('significant');
  await settled(page);
  await expect(draft(page).getByText(/Reclassify the change in .* as significant/)).toBeVisible();
  await expect(classOf(2)).toHaveValue('significant');
  await guides.getByRole('checkbox').nth(3).check();
  await page.getByRole('button', { name: 'Reclassify as supporting' }).click();
  await settled(page);
  await expect(page.getByText('1 selected')).toHaveCount(0);
  await expect(classOf(3)).toHaveValue('supporting');
  await guides.getByRole('checkbox').nth(0).check();
  await guides.getByRole('checkbox').nth(1).check();
  await page.getByRole('button', { name: 'New group from selection…' }).click();
  await dialog(page).getByLabel('Title').fill('Fresh docs');
  await addToDraft(page);
  await expect(draft(page).getByRole('listitem')).toHaveCount(3);
  await expect(page.getByRole('heading', { name: 'Fresh docs' })).toBeVisible();
  await expect(section(page, 'Fresh docs').getByRole('article')).toHaveCount(2);

  await applyAndWait(page);
  await expect(page.getByRole('heading', { name: 'Fresh docs' })).toBeVisible();
  await expect(section(page, 'Fresh docs').getByRole('article')).toHaveCount(2);
  const classes = await section(page, 'Guides').locator('article .cls').allTextContents();
  expect(classes.join(' ')).toContain('significant');
  expect(classes.join(' ')).toContain('supporting');
});

test('edit reason and tags with validation', async ({ app: page }) => {
  await toggle(page).click();
  const card = section(page, 'Guides').getByRole('article').first();
  await card.getByRole('button', { name: 'Edit reason / tags' }).click();
  await dialog(page).getByLabel('Reason').fill('A new reason.');
  await dialog(page).getByLabel(/^Tags/).fill('not-a-tag');
  await dialog(page).getByRole('button', { name: 'Add to draft' }).click();
  await expect(dialog(page).getByRole('alert')).toContainText('not a known tag');
  await dialog(page).getByLabel(/^Tags/).fill('docs x-my-tag');
  await dialog(page).getByRole('button', { name: 'Add to draft' }).click();
  await expect(dialog(page)).toHaveCount(0);
  await expect(page.getByText('A new reason.')).toBeVisible();
  await applyAndWait(page);
  await expect(page.getByText('A new reason.')).toBeVisible();
  await expect(page.getByText('x-my-tag').first()).toBeVisible();
});

test('move groups up and down, including twice in a row', async ({ app: page }) => {
  await toggle(page).click();
  const names = ['Harden widget creation', 'Handlers', 'Tests for the handlers', 'Guides'];
  const order = async () => (await headings(page)).filter((t) => names.includes(t));
  expect(await order()).toEqual(names);
  await menu(page, 'Harden widget creation', 'Move down');
  await settled(page);
  await expect(draft(page).getByText(/Reorder the top-level groups: "Handlers", "Harden widget creation"/)).toBeVisible();
  expect(await order()).toEqual(['Handlers', 'Harden widget creation', 'Tests for the handlers', 'Guides']);
  // a second reorder of the same sibling set works against the previewed order
  await menu(page, 'Guides', 'Move up');
  await settled(page);
  await expect(draft(page).getByRole('listitem')).toHaveCount(2);
  const previewed = ['Handlers', 'Harden widget creation', 'Guides', 'Tests for the handlers'];
  expect(await order()).toEqual(previewed);
  await applyAndWait(page);
  expect(await order()).toEqual(previewed);
});

test('delete a group into another', async ({ app: page }) => {
  await toggle(page).click();
  await menu(page, 'Guides', 'Delete…');
  await dialog(page).getByLabel(/^Move its changes/).selectOption({ label: 'Tests for the handlers' });
  await addToDraft(page);
  await expect(draft(page).getByText(/Delete "Guides", moving its contents into "Tests for the handlers"/)).toBeVisible();
  await applyAndWait(page);
  await expect(page.getByRole('heading', { name: 'Guides', exact: true })).toHaveCount(0);
});

test.describe('refused', () => {
  test.use({ tolerateResourceErrors: true });

  test('a refusing op shows the message, keeps the last good display and disables Apply until undone', async ({ app: page }) => {
    await toggle(page).click();
    await menu(page, 'Guides', 'Rename…');
    await dialog(page).getByLabel('Title').fill('Renamed guides');
    await addToDraft(page);
    await expect(page.getByRole('heading', { name: 'Renamed guides' })).toBeVisible();
    // "Harden widget creation" is used by the tour: deleting it with nowhere for the steps to go is refused
    await menu(page, 'Harden widget creation', 'Delete…');
    await dialog(page).getByRole('button', { name: 'Add to draft' }).click();
    const alert = draft(page).getByRole('alert');
    await expect(alert).toBeVisible();
    await expect(alert).toContainText('The preview still shows your last good edits');
    await expect(draft(page).getByRole('listitem')).toHaveCount(2);
    await expect(apply(page)).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Apply', exact: true })).toBeDisabled();
    // the last good display is kept
    await expect(page.getByRole('heading', { name: 'Renamed guides' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Harden widget creation', exact: true })).toBeVisible();
    await expect(page).toHaveURL(new RegExp(`${STORY.replace('.', '\\.')}$`));

    await draft(page).getByRole('button', { name: 'Undo last' }).click();
    await settled(page);
    await expect(alert).toHaveCount(0);
    await expect(apply(page)).toBeEnabled();
    await expect(draft(page).getByRole('listitem')).toHaveCount(1);
    await draft(page).getByRole('button', { name: 'Remove last edit' }).click();
    await expect(draft(page).getByRole('listitem')).toHaveCount(0);
    await expect(apply(page)).toBeDisabled();
    await expect(page.getByRole('heading', { name: 'Guides', exact: true })).toBeVisible();

    await menu(page, 'Guides', 'Rename…');
    await dialog(page).getByLabel('Title').fill('Again');
    await addToDraft(page);
    await draft(page).getByRole('button', { name: 'Discard all' }).click();
    await expect(draft(page).getByText('No edits queued.')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Guides', exact: true })).toBeVisible();
    await expect(page.getByText(/^Previewing/)).toHaveCount(0);
  });
});

test('marking is off while a draft exists', async ({ app: page }) => {
  await toggle(page).click();
  await menu(page, 'Guides', 'Rename…');
  await dialog(page).getByLabel('Title').fill('Locked');
  await addToDraft(page);
  const mark = page.getByRole('button', { name: 'Mark reviewed', exact: true }).first();
  await expect(mark).toBeDisabled();
  await expect(mark).toHaveAttribute('title', 'Apply or discard your edits first');
  await expect(page.getByRole('button', { name: 'Mark everything reviewed' })).toBeDisabled();
  await expect(page.getByText(/Apply or discard your edits first/).first()).toBeVisible();
  await page.keyboard.press('j');
  await page.keyboard.press('r');
  await expect(reviewedText(page, 0)).toBeVisible();
  await page.getByRole('button', { name: 'Discard', exact: true }).click();
  await expect(mark).toBeEnabled();
});

test('the banner Apply works, and the preview matches the applied story', async ({ app: page }) => {
  await toggle(page).click();
  await menu(page, 'Guides', 'Rename…');
  await dialog(page).getByLabel('Title').fill('Via banner');
  await addToDraft(page);
  await page.getByRole('button', { name: 'Apply', exact: true }).click();
  await expect(page).toHaveURL(/story\.edit-1\.json/);
  await expect(page.getByRole('heading', { name: 'Via banner' })).toBeVisible();
});

test('rapid ops end with the final preview only; a slow stale response is ignored', async ({ app: page }) => {
  let calls = 0;
  await page.route('**/api/edit-preview/**', async (route) => {
    const n = ++calls;
    if (n === 1) await new Promise((r) => setTimeout(r, 1500));
    await route.continue().catch(() => undefined);
  });
  await toggle(page).click();
  await menu(page, 'Guides', 'Rename…');
  await dialog(page).getByLabel('Title').fill('First name');
  await dialog(page).getByRole('button', { name: 'Add to draft' }).click();
  await expect.poll(() => calls).toBe(1);
  await expect(page.getByRole('heading', { name: 'First name' })).toHaveCount(0);
  await menu(page, 'Guides', 'Rename…');
  await dialog(page).getByLabel('Title').fill('Second name');
  await dialog(page).getByRole('button', { name: 'Add to draft' }).click();
  await expect(page.getByRole('heading', { name: 'Second name' })).toBeVisible();
  await page.waitForTimeout(1800);
  await expect(page.getByRole('heading', { name: 'Second name' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'First name' })).toHaveCount(0);
  await expect(draft(page).getByRole('listitem')).toHaveCount(2);
  expect(calls).toBe(2);
});

test('double-clicking Apply posts once', async ({ app: page }) => {
  let posts = 0;
  await page.route('**/api/edit/**', async (route) => {
    posts++;
    await new Promise((r) => setTimeout(r, 400));
    await route.continue();
  });
  await toggle(page).click();
  await menu(page, 'Guides', 'Rename…');
  await dialog(page).getByLabel('Title').fill('Once');
  await addToDraft(page);
  await apply(page).dblclick();
  await expect(page).toHaveURL(/story\.edit-1\.json/);
  expect(posts).toBe(1);
});

test('Escape closes a menu and a dialog and returns focus', async ({ app: page }) => {
  await toggle(page).click();
  const button = section(page, 'Guides').getByRole('button', { name: 'Group actions for Guides' });
  await button.click();
  await expect(page.getByRole('menu')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('menu')).toHaveCount(0);
  await expect(button).toBeFocused();
  await menu(page, 'Guides', 'Rename…');
  await expect(dialog(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(dialog(page)).toHaveCount(0);
  await expect(button).toBeFocused();
});

test('shortcuts do not fire while typing in a dialog field', async ({ app: page }) => {
  await toggle(page).click();
  await menu(page, 'Guides', 'Rename…');
  await dialog(page).getByLabel('Title').fill('');
  await page.keyboard.type('ehjk1');
  await expect(dialog(page).getByLabel('Title')).toHaveValue('ehjk1');
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'true');
  await expect(page).not.toHaveURL(/view=|hide=/);
});
