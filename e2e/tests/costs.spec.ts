import { expect, test } from '@playwright/test';
import { contact, register, signIn } from './helpers';

const day = (ahead: number) => new Date(Date.now() + ahead * 864e5).toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' });

test('a supplier fee is approved by someone else and counts as a handling cost', async ({ page }) => {
  const claim = await register(page);
  const invoice = `INV-${Date.now()}`;
  await signIn(page, await contact(page));
  await page.goto(claim);
  await page.getByRole('button', { name: 'Add a supplier fee' }).click();
  await page.getByLabel('Supplier', { exact: true }).fill('Harbour Assessors');
  await page.getByLabel('Invoice number').fill(invoice);
  await page.getByLabel('Amount').fill('350');
  await page.getByLabel('Date of the work').fill(day(0));
  await page.getByLabel('What is it for?').fill('Site visit and report.');
  await page.getByRole('button', { name: 'Send for approval' }).click();
  await expect(page.getByText('Waiting for approval', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Approve fee' })).toHaveCount(0);

  await signIn(page, 'Helen Moore');
  await expect(page.getByRole('heading', { name: 'Supplier fees to approve' })).toBeVisible();
  await page.goto(claim);
  await page.getByRole('button', { name: 'Approve fee' }).click();
  await page.getByLabel('What did you check?').fill('The report.');
  await page.getByRole('button', { name: 'Approve', exact: true }).click();
  await expect(page.locator('.sums', { hasText: 'Handling cost' })).toContainText('NZ$350.00');
});

test('hours are recorded and corrected without losing the first entry', async ({ page }) => {
  // The test database is kept between runs, so each run picks its own time.
  const at = (minutes: number) => `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`;
  const start = Math.floor(Math.random() * 1200);
  await signIn(page, 'Owen Scott');
  await page.getByRole('link', { name: 'Hours', exact: true }).click();
  await page.getByRole('button', { name: 'Record time' }).click();
  await page.getByLabel('Day').fill(day(-1 - Math.floor(Math.random() * 26)));
  await page.getByLabel('Start').fill(at(start));
  await page.getByLabel('Finish').fill(at(start + 150));
  await page.getByLabel('Which claim was it for?').selectOption('none');
  await page.getByLabel('What did you work on?').fill('Checked payments.');
  await page.getByRole('button', { name: 'Save time' }).click();
  await expect(page.getByText(`${at(start)} to ${at(start + 150)}, 2 h 30 min`)).toBeVisible();
  await page.locator('.entry > div', { hasText: `${at(start)} to` }).getByRole('button', { name: 'Correct this' }).click();
  await page.getByLabel('Finish').fill(at(start + 90));
  await page.getByLabel('Why does it change?').fill('Wrong finish time.');
  await page.getByRole('button', { name: 'Save correction' }).click();
  await expect(page.getByText(`${at(start)} to ${at(start + 90)}, 1 h 30 min`)).toBeVisible();
  await expect(page.getByText(`${at(start)} to ${at(start + 150)}, 2 h 30 min, replaced`)).toBeVisible();
});

test('the Head of Finance sets a budget and a manager sees the result', async ({ page }) => {
  await signIn(page, 'Sarah King');
  await page.getByRole('link', { name: 'Costs and budgets' }).click();
  await page.getByRole('button', { name: 'Set a budget' }).click();
  await page.getByLabel('Department').selectOption({ label: await page.getByLabel('Department').locator('option', { hasText: 'Claims' }).innerText() });
  await page.getByLabel('Monthly budget').fill('100');
  await page.getByLabel('Reason').fill('Test budget.');
  await page.getByRole('button', { name: 'Save budget' }).click();
  await expect(page.getByRole('heading', { name: 'Claims is over budget' })).toBeVisible();
  await page.getByRole('button', { name: 'Set a budget' }).click();
  await page.getByLabel('Department').selectOption({ label: await page.getByLabel('Department').locator('option', { hasText: 'Finance' }).innerText() });
  const next = page.getByLabel('From', { exact: true }).locator('option').nth(2);
  const name = await next.innerText();
  await page.getByLabel('From', { exact: true }).selectOption({ label: name });
  await page.getByLabel('Monthly budget').fill('901');
  await page.getByLabel('Reason').fill('Planned ahead.');
  await page.getByRole('button', { name: 'Save budget' }).click();
  await expect(page.getByText(`NZ$901.00 a month from ${name}`).first()).toBeVisible();
  await signIn(page, 'Ruby Evans');
  await page.getByRole('link', { name: 'Costs and budgets' }).click();
  await expect(page.getByRole('cell', { name: /over$/ })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Set a budget' })).toHaveCount(0);
});
