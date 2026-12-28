import { expect, test } from '@playwright/test';
import { register, signIn } from './helpers';

test('no page scrolls sideways on a phone', async ({ page }) => {
  const claim = await register(page);
  const fits = async (path: string) => {
    await page.goto(path);
    await expect(page.getByRole('heading').first()).toBeVisible();
    await page.waitForLoadState('networkidle');
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth), path).toBeLessThanOrEqual(0);
  };
  for (const path of ['/', '/claims', '/claims/new', claim, '/customers', '/customers/new', '/customers/1', '/customers/1/quote', '/policies/1', '/quotes', '/hours', '/login']) await fits(path);
  await signIn(page, 'Helen Moore');
  for (const path of ['/', '/costs', '/reports', '/reports/records?what=new-claims&from=2026-12-01&to=2026-12-20', '/team', '/hours', claim]) await fits(path);
  await signIn(page, 'Ruby Evans');
  await fits('/ledger');
  await fits('/forecasts');
});
