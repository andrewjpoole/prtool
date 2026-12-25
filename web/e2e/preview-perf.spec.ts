import { expect, STORY, test } from './fixtures';
import { makeStory, routeStory } from './synthetic';

test('a preview swap on a 400-unit story is quick', async ({ app: page }, info) => {
  const story = makeStory(400, { groups: 20 });
  await routeStory(page, story);
  const renamed = { ...story, groups: story.groups.map((g, i) => (i === 0 ? { ...g, title: 'Renamed in preview' } : g)) };
  await page.route('**/api/edit-preview/**', (r) => r.fulfill({ json: renamed }));
  await page.goto(STORY);
  await expect(page.getByText(/Reviewed 0 of 400/)).toBeVisible();
  await page.getByRole('button', { name: /^Edit groups/ }).click();
  await page.locator('#g-0').getByRole('button', { name: /^Group actions for/ }).click();
  await page.getByRole('menuitem', { name: 'Rename…' }).click();
  await page.getByRole('dialog').getByLabel('Title').fill('Renamed in preview');
  const t0 = Date.now();
  await page.getByRole('dialog').getByRole('button', { name: 'Add to draft' }).click();
  await expect(page.getByRole('heading', { name: 'Renamed in preview' })).toBeVisible();
  const ms = Date.now() - t0;
  console.log('400-unit preview swap ms', ms);
  info.annotations.push({ type: 'numbers', description: `queue to swap ${ms} ms (150 ms debounce included, response routed locally)` });
  expect(ms).toBeLessThan(3000);
});
