import { expect, test } from '@playwright/test';
import { confirm, contact, nextPerson, propose, receiveEvidence, register, signIn } from './helpers';

test('a leak goes from the first report to a closed claim', async ({ page }) => {
  const claim = await register(page);
  const officer = await contact(page);

  await signIn(page, officer);
  await page.goto(claim);
  await receiveEvidence(page);
  await propose(page, '15,000');
  await expect(page.getByText('Waiting for a decision').first()).toBeVisible();
  await expect(page.getByText('This needs at least the Claims Manager level.').first()).toBeVisible();
  await expect(page.getByRole('button', { name: 'Approve settlement' })).toHaveCount(0);
  const manager = await nextPerson(page);
  expect(['Grace Wilson', 'Tom Fraser']).toContain(manager);

  await signIn(page, manager);
  await expect(page.getByRole('heading', { name: 'Your tasks' })).toBeVisible();
  await page.goto(claim);
  await confirm(page, 'Approve settlement', 'Reasons for your decision', /^Approve NZ/);
  await expect(page.getByText('Approved, with Finance')).toBeVisible();

  await signIn(page, 'Noah Bennett');
  await page.goto(claim);
  await expect(page.getByLabel('Amount')).toHaveValue('15000.00');
  await page.getByRole('button', { name: 'Prepare payment' }).click();
  await expect(page.getByText('Waiting for an independent check')).toBeVisible();
  expect(await nextPerson(page)).toBe('Ruby Evans');

  await signIn(page, 'Ruby Evans');
  await page.goto(claim);
  await confirm(page, 'Release payment', 'What did you check?', /^Release NZ/);
  await expect(page.getByText('Released, waiting for the result')).toBeVisible();

  await signIn(page, 'Noah Bennett');
  await page.goto(claim);
  await page.getByRole('button', { name: 'Record the result' }).click();
  await page.getByLabel('Simulated result').selectOption('Paid');
  await page.getByLabel('What confirms this?').fill('Simulated bank confirmation.');
  await page.getByRole('button', { name: 'Save result' }).click();
  await page.getByLabel('What did you compare?').fill('One payment against the approved total.');
  await page.getByRole('button', { name: 'Confirm it matches' }).click();
  await expect(page.getByText('Paid, customer to be told')).toBeVisible();

  await signIn(page, officer);
  await page.goto(claim);
  await page.getByLabel('How and when was the customer told?').fill('Emailed today.');
  await page.getByRole('button', { name: 'Record and close claim' }).click();
  await expect(page.locator('main > p').nth(1)).toHaveText('Closed');
  await expect(page.getByText('Customer told and claim closed')).toBeVisible();
});

test('a concern stops the claim until the independent reviewer clears it', async ({ page }) => {
  const claim = await register(page);
  const officer = await contact(page);
  await signIn(page, officer);
  await page.goto(claim);
  await receiveEvidence(page);
  await page.getByRole('button', { name: 'Raise a concern' }).click();
  await page.locator('#hold-reason').selectOption('InconsistentEvidence');
  await page.getByLabel('What did you observe?').fill('The invoice is dated before the leak.');
  await page.getByRole('button', { name: 'Put on hold' }).click();
  await expect(page.getByText('On hold for an independent review')).toBeVisible();
  await expect(page.getByLabel('Full proposed settlement')).toHaveCount(0);

  const reviewer = (await page.locator('aside li', { hasText: 'Independent review' }).locator('strong').innerText()).trim();
  await signIn(page, reviewer);
  await page.goto(claim);
  await confirm(page, 'Clear this hold', 'Findings and evidence', 'Clear hold');
  await expect(page.getByText('On hold for an independent review')).toHaveCount(0);
  await signIn(page, officer);
  await page.goto(claim);
  await propose(page, '4000');
  await confirm(page, 'Approve settlement', 'Reasons for your decision', /^Approve NZ/);
  await expect(page.getByText('Approved, with Finance')).toBeVisible();
});

test('a decline goes to a manager and the customer can ask for a review', async ({ page }) => {
  const claim = await register(page);
  const officer = await contact(page);
  await signIn(page, officer);
  await page.goto(claim);
  await receiveEvidence(page);
  await page.getByLabel('Decline the claim').check();
  await page.getByLabel('Potential settlement').fill('3000');
  await page.getByLabel('Reasons').fill('Gradual damage.');
  await page.getByRole('button', { name: 'Send for a decision' }).click();
  await expect(page.getByText('Waiting for a decision').first()).toBeVisible();
  const manager = await nextPerson(page);
  await signIn(page, manager);
  await page.goto(claim);
  await confirm(page, 'Decline claim', 'Reasons for your decision', 'Decline claim');
  await expect(page.getByText('Declined').first()).toBeVisible();
  await signIn(page, 'Mia Carter');
  await page.goto(claim);
  await confirm(page, 'Record a review request', 'Why does the customer disagree?', 'Save request');
  await expect(page.getByText('Being reviewed')).toBeVisible();
  expect(await page.getByText(/Reviewer: /).innerText()).not.toContain(manager);
});

test('a refused form keeps what was typed', async ({ page }) => {
  const claim = await register(page);
  await signIn(page, await contact(page));
  await page.goto(claim);
  await receiveEvidence(page);
  await propose(page, '100.005');
  await expect(page.locator('p[role=alert]')).toContainText('two decimal places');
  await expect(page.getByLabel('Full proposed settlement')).toHaveValue('100.005');
  await expect(page.getByLabel('Reasons')).toHaveValue('Matches the estimate less the excess.');
});

test('an unclear comma is questioned and never removed', async ({ page }) => {
  const claim = await register(page);
  await signIn(page, await contact(page));
  await page.goto(claim);
  await receiveEvidence(page);
  await propose(page, '5000,01');
  await expect(page.locator('p[role=alert]')).toContainText('full stop before the cents');
  await expect(page.getByText('Under review')).toBeVisible();
});

test('people only reach what their job allows', async ({ page }) => {
  const claim = await register(page);
  await signIn(page, 'Noah Bennett');
  await page.goto(claim);
  await expect(page.getByText('This claim does not exist, or your job does not give you access to it.')).toBeVisible();
  await page.context().clearCookies();
  await page.goto(claim);
  await expect(page).toHaveURL(/\/login$/);

  await page.getByLabel('Work email').fill('alex.young@workforceiq.example');
  await page.getByLabel('Password').fill('wrong');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.locator('p[role=alert]')).toContainText('email or password is wrong');
  await signIn(page, 'Alex Young');
  await expect(page.getByRole('heading', { name: 'People and access' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Claims' })).toHaveCount(0);
});

test('the policy button opens the assistant, or says how to start it', async ({ page, context }) => {
  await signIn(page, 'Mia Carter');
  await page.route('http://127.0.0.1:8765/', route => route.abort());
  await page.getByRole('button', { name: 'Ask about a policy' }).click();
  await expect(page.getByText('The policy assistant is not running')).toBeVisible();
  await context.route('http://127.0.0.1:8765/', route => route.fulfill({ contentType: 'text/html', body: '<h1>Assistant</h1>' }));
  await page.unroute('http://127.0.0.1:8765/');
  const opened = context.waitForEvent('page');
  await page.getByRole('button', { name: 'Ask about a policy' }).click();
  await expect((await opened).getByRole('heading', { name: 'Assistant' })).toBeVisible();
});
