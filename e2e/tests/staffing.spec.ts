import { expect, test } from '@playwright/test';
import { contact, register, signIn } from './helpers';

const day = (n: number) => new Date(Date.now() + n * 86_400_000).toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' });

test('work moves to the cover while someone is away, and a manager can choose another person', async ({ page }) => {
  const claim = await register(page);
  const officer = await contact(page);
  const cover = officer === 'Liam Walker' ? 'Ana Reid' : 'Liam Walker';

  await signIn(page, officer);
  await page.goto('/hours');
  await page.getByRole('button', { name: 'Add days away' }).click();
  await page.getByLabel('First day').fill(day(0));
  await page.getByLabel('Last day').fill(day(6));
  await page.getByLabel('Who covers?').selectOption({ label: `${cover}, Claims Officer` });
  await page.getByRole('button', { name: 'Save and move the work' }).click();
  await expect(page.getByText(`${cover} covers.`)).toBeVisible();
  await page.goto(claim);
  await expect(page.getByText(`${cover} takes over the claim, because ${officer} is away.`)).toBeVisible();

  await signIn(page, 'Grace Wilson');
  await page.goto('/team');
  await expect(page.getByText('. Away until')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Who handles which insurance' })).toBeVisible();
  await expect(page.getByText(`Only ${cover} is at work today.`).first()).toBeVisible();
  await page.goto(claim);
  await page.getByRole('button', { name: 'Give to someone else' }).click();
  await expect(page.getByText(`Away then: ${officer}.`)).toBeVisible();
  await page.goto('/team');
  await page.getByRole('button', { name: 'Remove' }).click();
  await page.getByRole('button', { name: 'Remove these days' }).click();
  await expect(page.getByText('Nobody has days away planned.')).toBeVisible();

  await page.goto(claim);
  await page.getByRole('button', { name: 'Give to someone else' }).click();
  await expect(page.getByText('Suggested')).toBeVisible();
  await expect(page.getByText('Handles house claims.').first()).toBeVisible();
  await page.getByRole('radio', { name: new RegExp(officer) }).check();
  await page.getByLabel('Reason', { exact: false }).first().fill('Back at work and knows the customer.');
  await page.getByRole('button', { name: 'Reassign' }).click();
  await expect(page.getByText(`is now with ${officer}.`).first()).toBeVisible();
});
