// Adds hours, supplier fees and budgets to the running demo. Run once, after sample-claims.mjs: node scripts/sample-costs.mjs
import { execFileSync } from 'node:child_process';
import { as, daysAgo, user } from './api.mjs';

// The sample claims were registered a moment ago. Give the demo claims a few days of history, so there is time to record.
execFileSync('psql', ['-q', '-d', 'workforceiq_dev', '-c', `update "Claims" set "ReceivedOn" = "LossDate" + 1, "CreatedAt" = "CreatedAt" - interval '2 days' where "Id" <= 4 and "ReceivedOn" > "LossDate" + 1`]);

const workday = n => { let d = n; while ([0, 6].includes(new Date(daysAgo(d) + 'T12:00:00Z').getUTCDay()) || /-12-2[56]$/.test(daysAgo(d))) d++; return daysAgo(d); };
const sarah = await as('sarah.king');
const month = daysAgo(0).slice(0, 8) + '01';
const monthly = { 'Customer Service': 900, Claims: 1400, Finance: 1200, Underwriting: 1500 };
for (const d of (await sarah.get('/costs')).departments)
  if (monthly[d.name] && d.budget == null) await sarah.post('/budgets', { departmentId: d.id, from: month, monthly: monthly[d.name], reason: 'First demo budget.', replacesId: null });

const time = async (who, n, start, finish, note, claimId = null) => (await as(who)).post('/hours', { requestId: crypto.randomUUID(), date: workday(n), start: start + ':00', finish: finish + ':00', breakMinutes: 0, note, claimId });
await time('mia.carter', 1, '09:00', '12:00', 'Calls and new quotes.');
await time('priya.shah', 1, '09:00', '13:00', 'Reviewed older houses.');
await time('kate.morgan', 2, '10:00', '12:00', 'Checked underwriting guides.');
await time('noah.bennett', 1, '09:00', '12:30', 'Payment checks.');
await time('ruby.evans', 1, '13:00', '15:00', 'Payment checks.');

const helen = await as('helen.moore');
const supplier = ['Harbour Assessors', 'Kauri Plumbing Reports', 'North Roof Surveys'];
let n = 0;
for (const { id } of (await helen.get('/claims')).rows.reverse()) {
  const claim = await helen.get(`/claims/${id}`);
  if (claim.status === 'Closed' || n >= 3) continue;
  const officer = user(claim.officer.name);
  const worked = [1, 2, 3].map(workday).filter(d => d >= claim.receivedOn);
  if (worked.length) await (await as(officer)).post('/hours', { requestId: crypto.randomUUID(), date: worked[0], start: `${9 + n * 2}:00:00`.padStart(8, '0'), finish: `${11 + n * 2}:00:00`, breakMinutes: 0, note: 'Reviewed the claim.', claimId: id });
  await (await as(officer)).post(`/claims/${id}/fees`, { requestId: crypto.randomUUID(), supplier: supplier[n], invoice: `INV-${3100 + n}`, description: 'Site visit and written report.', amount: [350, 420, 610][n], incurredOn: daysAgo(0) });
  if (n < 2) await helen.post(`/claims/${id}/fees/${(await helen.get(`/claims/${id}`)).costs.fees[0].id}/decide`, { approve: true, reason: 'Matches the report we received.' });
  n++;
}
console.log(`Added budgets, hours and ${n} supplier fees. One fee is waiting for approval.`);
