'use client';

import { useParams, useRouter } from 'next/navigation';
import { useEffect, useState } from 'react';
import { amount, Check, Choice, Form, Money, Text, words } from '@/components/Form';
import Shell from '@/components/Shell';
import { CONSTRUCTION, day, FLOOD, get, lastDay, money, OCCUPANCY, post, PRODUCT, today, type Policy, type Product } from '@/lib/api';

export default function Page() { return <Shell><Prepare /></Shell>; }

const EXCESSES = [500, 750, 1000, 2000, 5000];
const SUM: Record<Product, string> = {
  House: 'The full cost of rebuilding the house, for example 750000', Contents: 'What it would cost to replace everything, for example 60000', Car: 'What the car is worth today, for example 18000',
};

function Prepare() {
  const { id } = useParams<{ id: string }>();
  const router = useRouter();
  const [ready, setReady] = useState<{ customer: string; kind: 'New' | 'Change' | 'Renewal'; policy: Policy | null } | null>(null);
  const [chosen, setChosen] = useState<Product>('House');
  const [problem, setProblem] = useState('');

  // ?policy=3&kind=Change starts from a policy. Without it this is something new.
  useEffect(() => {
    const query = new URLSearchParams(location.search);
    const policy = query.get('policy');
    Promise.all([get<{ name: string }>(`/customers/${encodeURIComponent(id)}`), policy ? get<Policy>(`/policies/${encodeURIComponent(policy)}`) : null])
      .then(([c, p]) => setReady({ customer: c.name, kind: p ? (query.get('kind') === 'Renewal' ? 'Renewal' : 'Change') : 'New', policy: p })).catch(e => setProblem(e.message));
  }, [id]);

  if (problem) return <main><h1>Quote not available</h1><p className="warn">{problem}</p></main>;
  if (!ready) return <main><p className="soft">Loading</p></main>;
  const { kind, policy } = ready;
  const latest = policy?.versions[0];
  const product = policy?.product ?? chosen;
  const risk = policy?.risk;
  const car = product === 'Car';

  async function send(f: FormData, requestId: string) {
    const made = await post<{ id: number }>('/quotes', {
      requestId, kind, customerId: Number(id), policyId: policy?.id ?? null, insuredItem: policy ? null : words(f, 'address'), product, yearBuilt: Number(words(f, 'year')),
      ...(product === 'House' && { construction: words(f, 'construction') }), ...(car ? { registration: words(f, 'plate'), youngestDriver: Number(words(f, 'driver')), businessUse: f.has('business'), parkedOnStreet: f.has('street'), modified: f.has('modified') }
        : { floodRisk: words(f, 'flood'), occupancy: words(f, 'occupancy'), alarm: f.has('alarm') }),
      declaredClaims: Number(words(f, 'claims')), sumInsured: amount(f, 'sum'), excess: Number(words(f, 'excess')), startsOn: kind === 'Renewal' ? null : words(f, 'start'),
    });
    router.push(`/quotes/${made.id}`);
  }

  return (
    <main>
      <h1>{kind === 'New' ? `Quote for ${ready.customer}` : kind === 'Change' ? `Change ${policy!.number}` : `Renew ${policy!.number}`}</h1>
      <p className="soft" style={{ margin: '.7rem 0 1.8rem', maxWidth: '62ch' }}>
        {policy && `${policy.insuredItem}. `}
        {kind === 'Renewal' ? `The new year starts on ${day(policy!.endsOn)}. ` : ''}
        {policy ? `Ask the customer whether anything about the ${car ? 'car' : 'home'} is different.` : 'You see the price straight away. Some quotes go to an underwriter first.'}
      </p>
      <Form submit={send} button="Work out the price">
        {!policy && <div><label htmlFor="product">What should be insured?</label><select id="product" value={product} onChange={e => setChosen(e.target.value as Product)}>{Object.entries(PRODUCT).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></div>}
        {!policy && (car ? <div className="pair"><Text name="address" label="Make and model" hint="For example Toyota Corolla" /><Text name="plate" label="Number plate" hint="Up to six letters and numbers" /></div>
          : <Text name="address" label="Address of the house" hint="Street, then suburb, for example 14 Kowhai Lane, Mount Eden" />)}
        {kind !== 'Renewal' && <Text name="start" type="date" label={kind === 'New' ? 'First day of cover' : 'When does the change start?'} min={today()} hint={policy ? `Cover ends after ${lastDay(policy.endsOn)}.` : 'From today up to 90 days ahead'} />}
        {car ? <>
          <div className="pair">
            <Text name="year" type="number" label="Year made" defaultValue={risk ? String(risk.yearBuilt) : undefined} />
            <Text name="driver" type="number" min="16" label="Age of the youngest driver" defaultValue={risk?.youngestDriver ? String(risk.youngestDriver) : undefined} />
          </div>
          <fieldset><legend>About the car</legend><Check name="business" label="It is used for work, not only for getting there" on={risk?.businessUse} /><Check name="street" label="It is parked on the street at night" on={risk?.parkedOnStreet} /><Check name="modified" label="The engine, wheels or suspension were changed" on={risk?.modified} /></fieldset>
        </> : <>
          <div className="pair">
            {product === 'House' && <><Text name="year" type="number" label="Year built" defaultValue={risk ? String(risk.yearBuilt) : undefined} />
            <Choice name="construction" label="Built from" options={CONSTRUCTION} defaultValue={risk?.construction} /></>}
            <Choice name="occupancy" label="How is it used?" options={OCCUPANCY} defaultValue={risk?.occupancy} />
            <Choice name="flood" label="Flood risk" options={FLOOD} defaultValue={risk?.floodRisk} />
          </div>
          {product === 'Contents' && <Check name="alarm" label="There is a monitored alarm" on={risk?.alarm} />}
        </>}
        <Text name="claims" type="number" min="0" label="Claims in the last five years" hint="Include claims with other insurers. Enter 0 if there were none." />
        <Money name="sum" label="Sum insured" hint={SUM[product]} defaultValue={latest?.sumInsured.toFixed(2)} />
        <Choice name="excess" label="Excess" hint="What the customer pays towards each claim" options={EXCESSES.map(x => [String(x), money(x)])} defaultValue={latest ? String(latest.excess) : undefined} />
      </Form>
    </main>
  );
}
