import { expect, test, type Page } from '@playwright/test';
import { signIn } from './helpers';

const today = () => new Date().toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' });

async function customer(page: Page, name: string) {
  await signIn(page, 'Mia Carter');
  await page.getByRole('link', { name: 'Customers', exact: true }).click();
  await page.getByRole('link', { name: 'Add a customer' }).click();
  await page.getByLabel('Full name').fill(name);
  await page.getByLabel('Email').fill(name.toLowerCase().replace(/ /g, '.') + '@customer.example');
  await page.getByLabel('Phone').fill('021 000 000');
  await page.getByLabel('I checked who').check();
  await page.getByRole('button', { name: 'Add customer' }).click();
  await expect(page.getByRole('heading', { name })).toBeVisible();
}

async function quote(page: Page, address: string, sum: string, use = 'Owner') {
  await page.getByRole('link', { name: 'Prepare a quote' }).click();
  await page.getByLabel('Address of the house').fill(address);
  await page.getByLabel('First day of cover').fill(today());
  await page.getByLabel('Year built').fill('2004');
  await page.getByLabel('Built from').selectOption('Timber');
  await page.getByLabel('How is it used?').selectOption(use);
  await page.getByLabel('Flood risk').selectOption('None');
  await page.getByLabel('Claims in the last five years').fill('0');
  await page.getByLabel('Sum insured').fill(sum);
  await page.getByLabel('Excess').selectOption('500');
  await page.getByRole('button', { name: 'Work out the price' }).click();
  await expect(page.getByRole('heading', { name: 'Price for a year' })).toBeVisible();
}

async function agree(page: Page, button: string) {
  await page.getByLabel('How did the customer agree?').fill('By phone today.');
  await page.getByLabel('I checked who').check();
  await page.getByRole('button', { name: button }).click();
}

test('a new customer gets a quote, a policy, a change and a cancellation', async ({ page }) => {
  const mark = Date.now();
  await customer(page, `Nina Park ${mark}`);
  await quote(page, `${mark} Test Road, Remuera`, '800,000');
  await expect(page.locator('.amount')).toHaveText('NZ$1,260.00');
  await agree(page, 'Customer agrees, issue the policy');
  await page.getByRole('link', { name: /^Open HSE-/ }).click();
  await expect(page.getByText('Covered until')).toBeVisible();

  await page.getByRole('link', { name: 'Change the cover' }).click();
  await expect(page.getByLabel('Sum insured')).toHaveValue('800000.00');
  await expect(page.getByLabel('Year built')).toHaveValue('2004');
  await page.getByLabel('When does the change start?').fill(today());
  await page.getByLabel('Claims in the last five years').fill('0');
  await page.getByLabel('Sum insured').fill('850000');
  await page.getByRole('button', { name: 'Work out the price' }).click();
  await expect(page.getByText('For the rest of this year the customer pays NZ$60.00')).toBeVisible();
  await agree(page, 'Customer agrees, change the policy');
  await page.getByRole('link', { name: /^Open HSE-/ }).click();
  await expect(page.getByText('NZ$850,000.00')).toBeVisible();
  await expect(page.getByText('NZ$800,000.00')).toBeVisible();

  await page.getByRole('button', { name: 'Cancel the policy' }).click();
  await page.getByLabel('First day without cover').fill(today());
  await page.getByLabel('Why does the customer').fill('Sold the house.');
  await page.getByLabel('I checked who').check();
  await page.getByRole('button', { name: 'Cancel this policy' }).click();
  await expect(page.getByText('Why it was cancelled')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Change the cover' })).toHaveCount(0);
});

test('an unusual house waits for an underwriter with enough authority', async ({ page }) => {
  const mark = Date.now();
  await customer(page, `Leo Hart ${mark}`);
  await quote(page, `${mark} Empty Street, Ponsonby`, '1200000', 'Empty');
  await expect(page.getByText('Priya Shah or Kate Morgan can decide this.')).toBeVisible();
  await expect(page.getByRole('button', { name: /Customer agrees/ })).toHaveCount(0);
  const url = page.url();
  await signIn(page, 'Ben Foster');
  await page.goto(url);
  await expect(page.getByRole('button', { name: 'Offer cover' })).toHaveCount(0);
  await signIn(page, 'Priya Shah');
  await page.getByRole('link', { name: `${mark} Empty Street, Ponsonby` }).click();
  await page.getByRole('button', { name: 'Offer cover' }).click();
  await page.getByLabel('Extra on the price').fill('10');
  await page.getByLabel('Conditions for the customer').fill('Someone checks the house every week.');
  await page.getByLabel('Reasons for your decision').fill('The owner moves in next month.');
  await page.getByRole('button', { name: 'Offer cover' }).click();
  await expect(page.getByText('Ready to offer')).toBeVisible();
  await expect(page.getByText('Added by the underwriter (+10%)')).toBeVisible();
  await signIn(page, 'Mia Carter');
  await page.goto(url);
  await agree(page, 'Customer agrees, issue the policy');
  await expect(page.getByRole('heading', { name: 'Policy issued' })).toBeVisible();
});
