import { expect, test } from '@playwright/test';
import { signIn } from './helpers';

test('a car is quoted, insured and claimed for', async ({ page }) => {
  const plate = 'T' + String(Date.now()).slice(-5);
  await signIn(page, 'Mia Carter');
  await page.goto('/customers/1/quote');
  await page.getByLabel('What should be insured?').selectOption('Car');
  await page.getByLabel('Make and model').fill('Mazda Demio');
  await page.getByLabel('Number plate').fill(plate);
  await page.getByLabel('First day of cover').fill(new Date().toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' }));
  await page.getByLabel('Year made').fill('2016');
  await page.getByLabel('Age of the youngest driver').fill('35');
  await page.getByLabel('It is parked on the street at night').check();
  await page.getByLabel('Claims in the last five years').fill('0');
  await page.getByLabel('Sum insured').fill('12000');
  await page.getByLabel('Excess').selectOption('500');
  await page.getByRole('button', { name: 'Work out the price' }).click();
  await expect(page.getByRole('heading', { name: new RegExp(plate) })).toBeVisible();
  await expect(page.getByText('On the street', { exact: true })).toBeVisible();
  await page.getByLabel('How did the customer agree?').fill('Agreed by phone.');
  await page.getByLabel(/identity/i).check();
  await page.getByRole('button', { name: 'Customer agrees, issue the policy' }).click();
  await expect(page.getByRole('link', { name: /^Open CAR-/ })).toBeVisible();

  await page.goto('/claims/new');
  const option = await page.getByLabel('Policy').locator('option').filter({ hasText: plate }).getAttribute('value');
  await page.getByLabel('Policy').selectOption(option!);
  await expect(page.getByLabel('Which parts of the car are affected?')).toBeVisible();
  await expect(page.getByLabel('A plumber has been')).toHaveCount(0);
});
