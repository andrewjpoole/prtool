import type { Locator, Page } from '@playwright/test';
import { expect, openStory, reviewedText, STORY, test } from './fixtures';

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
}

async function applyAndWait(p: Page, file = 'story.edit-1.json') {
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

test('merge two groups', async ({ app: page }) => {
  await toggle(page).click();
  await menu(page, 'Guides', 'Merge into…');
  await dialog(page).getByLabel('Merge into').selectOption({ label: 'Handlers' });
  await addToDraft(page);
  await expect(draft(page).getByText('Merge "Guides" into "Handlers"')).toBeVisible();
  const before = await section(page, 'Handlers').getByRole('article').count();
  await applyAndWait(page);
  await expect(page.getByRole('heading', { name: 'Guides', exact: true })).toHaveCount(0);
  expect(await section(page, 'Handlers').getByRole('article').count()).toBe(before + 4);
});

test('select cards and move them to another group', async ({ app: page }) => {
  await toggle(page).click();
  const guides = section(page, 'Guides');
  await guides.getByRole('checkbox').nth(0).check();
  await guides.getByRole('checkbox').nth(1).check();
  await expect(page.getByText('2 selected')).toBeVisible();
  await page.getByRole('button', { name: 'Move to group…' }).click();
  await dialog(page).getByLabel('Move to').selectOption({ label: 'Handlers' });
  await addToDraft(page);
  await expect(page.getByText('2 selected')).toHaveCount(0);
  await expect(draft(page).getByText('Move 2 changes to "Handlers"')).toBeVisible();
  const handlers = await section(page, 'Handlers').getByRole('article').count();
  const guidesBefore = await guides.getByRole('article').count();
  await applyAndWait(page);
  expect(await section(page, 'Handlers').getByRole('article').count()).toBe(handlers + 2);
  expect(await section(page, 'Guides').getByRole('article').count()).toBe(guidesBefore - 2);
});

test('create a group from a selection, and reclassify one card and a selection', async ({ app: page }) => {
  await toggle(page).click();
  const guides = section(page, 'Guides');
  await guides.getByRole('checkbox').nth(0).check();
  await guides.getByRole('checkbox').nth(1).check();
  await page.getByRole('button', { name: 'New group from selection…' }).click();
  await dialog(page).getByLabel('Title').fill('Fresh docs');
  await addToDraft(page);

  // one card: its class select
  await guides.getByRole('combobox', { name: /^Class of the change/ }).nth(2).selectOption('significant');
  await expect(draft(page).getByText(/Reclassify the change in .* as significant/)).toBeVisible();
  // a selection
  await guides.getByRole('checkbox').nth(3).check();
  await page.getByRole('button', { name: 'Reclassify as supporting' }).click();
  await expect(page.getByText('1 selected')).toHaveCount(0);
  await expect(draft(page).getByText(/as supporting/)).toBeVisible();
  await expect(draft(page).getByRole('listitem')).toHaveCount(3);
  await expect(page.getByText('edited in draft').first()).toBeVisible();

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
  await applyAndWait(page);
  await expect(page.getByText('A new reason.')).toBeVisible();
  await expect(page.getByText('x-my-tag').first()).toBeVisible();
});

test('move groups up and down', async ({ app: page }) => {
  await toggle(page).click();
  const order = () => page.locator('section.group > .section-head h2').allTextContents();
  const before = (await order()).filter((t) => ['Harden widget creation', 'Handlers', 'Tests for the handlers', 'Guides'].includes(t));
  expect(before).toEqual(['Harden widget creation', 'Handlers', 'Tests for the handlers', 'Guides']);
  await section(page, 'Harden widget creation').getByRole('button', { name: /^Group actions for/ }).click();
  await page.getByRole('menuitem', { name: 'Move down' }).click();
  await expect(draft(page).getByText(/Reorder the top-level groups: "Handlers", "Harden widget creation"/)).toBeVisible();
  // a second reorder of the same set is refused while one is pending
  await section(page, 'Guides').getByRole('button', { name: /^Group actions for/ }).click();
  await page.getByRole('menuitem', { name: 'Move up' }).click();
  await expect(page.getByRole('alert').filter({ hasText: 'pending reorder' })).toBeVisible();
  await expect(draft(page).getByRole('listitem')).toHaveCount(1);
  await applyAndWait(page);
  const after = (await order()).filter((t) => before.includes(t));
  expect(after).toEqual(['Handlers', 'Harden widget creation', 'Tests for the handlers', 'Guides']);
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

  test('a refused edit shows the server message and keeps the draft; undo and discard', async ({ app: page }) => {
    await toggle(page).click();
    // "Harden widget creation" is used by the tour: deleting it with nowhere for the steps to go is refused
    await menu(page, 'Harden widget creation', 'Delete…');
    await addToDraft(page);
    await menu(page, 'Guides', 'Rename…');
    await dialog(page).getByLabel('Title').fill('Renamed guides');
    await addToDraft(page);
    await expect(draft(page).getByRole('listitem')).toHaveCount(2);
    await apply(page).click();
    const alert = draft(page).getByRole('alert');
    await expect(alert).toBeVisible();
    await expect(alert).toContainText('Your draft is kept');
    await expect(page).toHaveURL(new RegExp(`${STORY.replace('.', '\\.')}$`));
    await expect(draft(page).getByRole('listitem')).toHaveCount(2);
    await expect(apply(page)).toBeEnabled();

    // undo the last, then the rest can be applied
    await draft(page).getByRole('button', { name: 'Undo last' }).click();
    await expect(draft(page).getByRole('listitem')).toHaveCount(1);
    await draft(page).getByRole('button', { name: 'Remove last edit' }).click();
    await expect(draft(page).getByRole('listitem')).toHaveCount(0);
    await expect(apply(page)).toBeDisabled();

    await menu(page, 'Guides', 'Rename…');
    await dialog(page).getByLabel('Title').fill('Again');
    await addToDraft(page);
    await draft(page).getByRole('button', { name: 'Discard all' }).click();
    await expect(draft(page).getByText('No edits queued.')).toBeVisible();
  });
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
