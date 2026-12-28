import { expect, type Page } from '@playwright/test';

export const PASSWORD = 'test-only-password';

export async function signIn(page: Page, name: string) {
  await page.context().clearCookies();
  await page.goto('/login');
  await page.getByLabel('Work email').fill(name.toLowerCase().replace(' ', '.') + '@workforceiq.example');
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByText(`${name},`)).toBeVisible();
}

/** Registers a claim as Customer Service and returns its page address. */
export async function register(page: Page, policy = /Olivia Turner.*HSE-/) {
  await signIn(page, 'Mia Carter');
  await page.getByRole('link', { name: 'Register a claim' }).click();
  const option = await page.getByLabel('Policy').locator('option').filter({ hasText: policy }).getAttribute('value');
  await page.getByLabel('Policy').selectOption(option!);
  await page.getByLabel('When did it happen?').fill('2026-12-20');
  await page.getByLabel('What happened?').fill('Water came through the kitchen ceiling after the upstairs bath overflowed.');
  await page.getByLabel('Which parts').fill('Kitchen ceiling and bench');
  await page.getByLabel('This involves water').check();
  await page.getByLabel('How should we contact').selectOption('Email');
  await page.getByRole('button', { name: 'Register claim' }).click();
  await expect(page.getByText('Under review')).toBeVisible();
  return page.url();
}

export const contact = async (page: Page) => (await page.locator('dt', { hasText: 'Claims contact' }).locator('+ dd').innerText()).trim();

/** The person named first under Next. */
export const nextPerson = async (page: Page) => (await page.locator('aside strong').first().innerText()).trim();

export async function receiveEvidence(page: Page) {
  await expect(page.getByRole('heading', { name: 'Evidence', exact: true })).toBeVisible();
  const buttons = page.getByRole('button', { name: 'Mark as received' });
  const missing = page.getByText('Still needed', { exact: true });
  for (let left = await buttons.count(); left > 0; left--) {
    await buttons.first().click();
    await page.getByLabel('What was received?').fill('Emailed by the customer.');
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(missing).toHaveCount(left - 1);
  }
}

export async function propose(page: Page, amount: string) {
  await page.getByLabel('Full proposed settlement').fill(amount);
  await page.getByLabel('Payee reference').fill('PAYEE-1001');
  await page.getByLabel('Reasons').fill('Matches the estimate less the excess.');
  await page.getByRole('button', { name: 'Send for a decision' }).click();
}

export async function confirm(page: Page, open: string, label: string | RegExp, send: string | RegExp) {
  await page.getByRole('button', { name: open, exact: true }).click();
  await page.getByLabel(label).fill('Checked against the file.');
  await page.getByRole('button', { name: send }).click();
}
