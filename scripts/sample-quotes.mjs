// Adds three customers with quotes at different stages. Run once, after scripts/start.sh: node scripts/sample-quotes.mjs
import { as, daysAgo } from './api.mjs';

const mia = await as('mia.carter');

async function quote(name, email, address, more) {
  const { id: customerId } = await mia.post('/customers', { requestId: crypto.randomUUID(), name, email, phone: 'Not a real number', identityChecked: true });
  const { id } = await mia.post('/quotes', {
    requestId: crypto.randomUUID(), kind: 'New', customerId, insuredItem: address, yearBuilt: 1998, construction: 'Timber', floodRisk: 'None', occupancy: 'Owner', declaredClaims: 0,
    sumInsured: 820000, excess: 500, startsOn: daysAgo(-7), ...more,
  });
  return `/quotes/${id}`;
}

const sold = await quote('Grace Nguyen', 'grace.nguyen@customer.example', '22 Rimu Street, New Lynn', { startsOn: daysAgo(0) });
await mia.post(`${sold}/accept`, { identityChecked: true, note: 'By phone, after reading the summary.' });
await quote('Peter Jones', 'peter.jones@customer.example', '5 Station Road, Papakura', { occupancy: 'Tenant', sumInsured: 690000, excess: 1000 });
await quote('Ruth Cooper', 'ruth.cooper@customer.example', '101 Victoria Avenue, Remuera', { yearBuilt: 1926, sumInsured: 1350000, floodRisk: 'Some', declaredClaims: 1 });
console.log('Added one policy, one open offer and one quote that needs an underwriter.');
