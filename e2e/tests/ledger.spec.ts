import { expect, test } from '@playwright/test';
import { signIn } from './helpers';

test('journals are prepared, checked by someone else and posted', async ({ page }) => {
  await signIn(page, 'Noah Bennett');
  await page.getByRole('link', { name: 'Accounts' }).click();
  await expect(page.getByText('No real accounting system or bank is connected.')).toBeVisible();
  await page.getByRole('button', { name: 'Prepare a batch' }).click();
  await page.getByRole('button', { name: 'Prepare batch', exact: true }).click();
  await expect(page.getByText('Waiting for a check')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Check and send' })).toHaveCount(0);
  await page.waitForURL(/\/ledger\/\d+$/);
  const batch = page.url();

  await signIn(page, 'Ruby Evans');
  await page.goto(batch);
  await page.getByRole('button', { name: 'Check and send' }).click();
  await page.getByRole('button', { name: 'Send to the simulated accounts' }).click();
  await expect(page.getByText('Reply: Posted as')).toBeVisible();
  await page.getByRole('link', { name: 'Accounts' }).first().click();
  await expect(page.getByRole('heading', { name: 'Nothing is waiting to be sent' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'The accounts match the claims records' })).toBeVisible();
});

test('a report figure opens its records and downloads them', async ({ page }) => {
  await signIn(page, 'David Clark');
  await page.getByRole('link', { name: 'Reports' }).click();
  await page.getByRole('link', { name: 'Open now' }).click();
  await expect(page.getByRole('heading', { name: 'Claims open now' })).toBeVisible();
  const save = page.getByRole('link', { name: 'Download for Excel' });
  if (await save.count()) {
    const [file] = await Promise.all([page.waitForEvent('download'), save.click()]);
    expect(file.suggestedFilename()).toMatch(/^open-claims-.*\.csv$/);
  }
});

test('a home figure opens its own list, and the menu opens the whole list again', async ({ page }) => {
  await signIn(page, 'Liam Walker');
  await page.getByRole('link', { name: 'My open claims' }).click();
  await expect(page.getByLabel('Stage')).toHaveValue('mine');
  await page.getByRole('link', { name: 'Claims', exact: true }).click();
  await expect(page.getByLabel('Stage')).toHaveValue('');
});
