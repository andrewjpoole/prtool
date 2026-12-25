import { expect, test as base, type Page } from '@playwright/test';
import fs from 'node:fs';
import { reviewsDir } from './global-setup';

export const STORY = '/s/example-org/example-repo/42/story.json';
export const TOTAL = 26;

interface Opts {
  /** Tests that provoke a 4xx/5xx on purpose: the browser logs those as console errors. */
  tolerateResourceErrors: boolean;
}

export const test = base.extend<Opts & { app: Page }>({
  baseURL: async ({}, use) => use(new URL(process.env['PRTOOL_LOGIN_URL']!).origin),
  tolerateResourceErrors: [false, { option: true }],
  app: async ({ page, tolerateResourceErrors }, use) => {
    fs.rmSync(reviewsDir, { recursive: true, force: true });
    const problems: string[] = [];
    const foreign: string[] = [];
    await page.addInitScript(() => {
      (window as unknown as { __csp: string[] }).__csp = [];
      document.addEventListener('securitypolicyviolation', (e) =>
        (window as unknown as { __csp: string[] }).__csp.push(`${e.violatedDirective} ${e.blockedURI}`),
      );
    });
    page.on('console', (m) => {
      if (m.type() !== 'error') return;
      if (tolerateResourceErrors && m.text().startsWith('Failed to load resource')) return;
      problems.push(`console: ${m.text()}`);
    });
    page.on('pageerror', (e) => problems.push(`pageerror: ${e.message}`));
    page.on('request', (r) => {
      const u = new URL(r.url());
      if (u.origin !== new URL(process.env['PRTOOL_LOGIN_URL']!).origin && u.protocol !== 'data:') foreign.push(r.url());
    });

    await page.goto(process.env['PRTOOL_LOGIN_URL']!);
    await use(page);

    expect(await page.evaluate(() => (window as unknown as { __csp?: string[] }).__csp ?? [])).toEqual([]);
    expect(await page.locator('script:not([src])').count()).toBe(0);
    expect(foreign).toEqual([]);
    expect(problems).toEqual([]);
  },
});

export { expect };

export async function openStory(page: Page, query = ''): Promise<void> {
  await page.goto(STORY + query);
  await expect(page.getByText(`Reviewed 0 of ${TOTAL}`).or(page.getByText(/Reviewed \d+ of 26/))).toBeVisible();
}

export function reviewedText(page: Page, n: number) {
  return page.getByText(`Reviewed ${n} of ${TOTAL}`);
}
