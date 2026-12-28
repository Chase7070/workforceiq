// Adds four claims at different stages to the running demo, using the same rules as the website.
// Run once, after scripts/start.sh: node scripts/sample-claims.mjs
import { as, daysAgo, user } from './api.mjs';

const mia = await as('mia.carter');
const policies = await mia.get('/policies');

async function register(customer, what, areas, cause, water, days) {
  const { id } = await mia.post('/claims', { requestId: crypto.randomUUID(), policyId: policies.find(p => p.customer === customer).id, lossDate: daysAgo(days), whatHappened: what, affectedAreas: areas, cause, waterDamage: water, plumberAttended: water, contactChannel: 'Email' });
  const officer = await as(user((await mia.get(`/claims/${id}`)).officer.name));
  return { path: `/claims/${id}`, officer };
}
async function evidence({ path, officer }) {
  for (const e of (await officer.get(path)).evidence) await officer.post(`${path}/evidence/${e.id}`, { status: 'Received', note: 'Emailed by the customer.' });
}

const leak = await register('Olivia Turner', 'The pipe under the kitchen sink split overnight and soaked the floor.', 'Kitchen floor and cupboards', 'Split pipe', true, 6);
await evidence(leak);
await leak.officer.post(`${leak.path}/proposals`, { kind: 'Settlement', amount: 15000, repairEstimate: 15500, mayExceedTopBand: false, reasons: 'Repair estimate of NZ$15,500.00 less the NZ$500.00 excess.', payeeReference: 'PAYEE-1001' });

const storm = await register('James Harris', 'Wind lifted part of the roof and rain came into two bedrooms.', 'Roof and two bedrooms', 'Storm', false, 12);
await evidence(storm);
await storm.officer.post(`${storm.path}/proposals`, { kind: 'Settlement', amount: 24000, repairEstimate: 25000, mayExceedTopBand: false, reasons: 'Repair estimate of NZ$25,000.00 less the NZ$1,000.00 excess.', payeeReference: 'PAYEE-1002' });
await (await as('grace.wilson')).post(`${storm.path}/proposals/${(await storm.officer.get(storm.path)).proposals[0].id}/decide`, { text: 'The storm date and photographs match. The estimate is itemised.' });

const fence = await register('Daniel Lee', 'A branch fell onto the back porch.', 'Back porch', '', false, 3);
await fence.officer.post(`${fence.path}/evidence-request`, { followUpOn: daysAgo(-7) });

const old = await register('Emma Robinson', 'The hallway ceiling is stained. The customer is not sure when it started.', 'Hallway ceiling', '', false, 9);
console.log('Added four claims:', [leak, storm, fence, old].map(c => c.path).join(', '));
