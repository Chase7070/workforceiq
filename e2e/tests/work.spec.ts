import { expect, test } from '@playwright/test';
import { contact, register, signIn } from './helpers';

const day = (ahead: number) => new Date(Date.now() + ahead * 864e5).toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' });

test('too much work is shown, raised and answered', async ({ page }) => {
  const claim = await register(page);
  const reference = await page.locator('main p').first().innerText();
  const officer = await contact(page);
  await signIn(page, officer);
  await page.getByRole('link', { name: 'Hours', exact: true }).click();
  const task = page.locator('.entry', { hasText: `Review ${reference}` }).first();
  await task.getByRole('button', { name: 'Change hours left' }).click();
  await page.getByLabel('Hours you still need').fill('70');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByRole('heading', { name: /^Your work does not fit by/ })).toBeVisible();
  await page.getByRole('link', { name: 'Home', exact: true }).click();
  await expect(page.getByRole('heading', { name: /^Your work does not fit by/ })).toBeVisible();
  await page.getByRole('link', { name: 'See your week and ask for a change' }).click();
  await task.getByRole('button', { name: 'Raise a concern' }).click();
  await page.getByLabel('What is the problem?').selectOption('TooMuchWork');
  await page.getByLabel('What is happening?').fill(`Too many reviews. ${reference}`);
  await page.getByLabel('What would help?').fill('Two more weeks.');
  await page.getByRole('button', { name: 'Send to Grace Wilson' }).click();
  await expect(page.getByText('Waiting for Grace Wilson').first()).toBeVisible();

  await signIn(page, 'Grace Wilson');
  await page.getByRole('link', { name: /^Answer/ }).click();
  const request = page.locator('section.next', { hasText: reference }).first();
  await request.getByRole('button', { name: 'Move the due day' }).click();
  await page.getByLabel('New due day').fill(day(14));
  await page.getByLabel('Your answer and the reasons').fill('Take the time it needs.');
  await page.getByRole('button', { name: 'Move it and answer' }).click();
  await expect(page.locator('section.next', { hasText: reference })).toHaveCount(0);

  await signIn(page, officer);
  await page.getByRole('link', { name: 'Hours', exact: true }).click();
  await expect(page.getByText('Grace Wilson: Take the time it needs.').first()).toBeVisible();
  await task.getByRole('button', { name: 'Change hours left' }).click();
  await page.getByLabel('Hours you still need').fill('1');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  expect(claim).toContain('/claims/');
});

test('overtime is asked for and answered before the work', async ({ page }) => {
  const why = `Month end ${Date.now()}.`;
  await signIn(page, 'Owen Scott');
  await page.getByRole('link', { name: 'Hours', exact: true }).click();
  await page.getByRole('button', { name: 'Ask for overtime' }).click();
  await page.getByLabel('Day', { exact: true }).fill(day(2 + Math.floor(Math.random() * 50)));
  await page.getByLabel('Extra hours').fill('2');
  await page.getByLabel('For which task?').selectOption('none');
  await page.getByLabel('Why is it needed?').fill(why);
  await page.getByLabel('What else could solve it?').fill('Nobody else is free.');
  await page.getByRole('button', { name: 'Send to Sarah King' }).click();
  await expect(page.getByText('Waiting for an answer').first()).toBeVisible();

  await signIn(page, 'Sarah King');
  await page.getByRole('link', { name: /^Answer/ }).click();
  const request = page.locator('section.next', { hasText: why });
  await request.getByRole('button', { name: 'Decline overtime' }).click();
  await page.getByLabel('Reason').fill('The payments can wait a day.');
  await page.getByRole('button', { name: 'Decline', exact: true }).click();
  await expect(request).toHaveCount(0);
});

test('a manager reads the report and an officer has none', async ({ page }) => {
  await signIn(page, 'David Clark');
  await page.getByRole('link', { name: 'Reports' }).click();
  for (const name of ['Quotes and policies', 'Claims', 'People, all departments', 'Money', 'Where claims wait longest']) await expect(page.getByRole('heading', { name, exact: true })).toBeVisible();
  await page.getByLabel('From').fill(day(-6));
  await page.getByRole('button', { name: 'Show this period' }).click();
  await expect(page.getByText('Compared with the same number of days before')).toBeVisible();
  await page.getByRole('link', { name: 'Costs and budgets' }).click();
  await expect(page.getByRole('heading', { name: /^Costs in/ })).toBeVisible();
  await signIn(page, 'Liam Walker');
  await expect(page.getByRole('link', { name: 'Reports' })).toHaveCount(0);
});
