'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { Form, Reveal, Text, words } from '@/components/Form';
import Identity from '@/components/Identity';
import Shell from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { day, KIND, money, period, PRODUCT, QUOTE, STATUS, time, type Product, type QuoteRow } from '@/lib/api';

export default function Page() { return <Shell><Customer /></Shell>; }

type Record = {
  id: number; name: string; email: string; phone: string; version: number; canEdit: boolean;
  policies: { id: number; number: string; product: Product; insuredItem: string; startsOn: string; endsOn: string; state: string; sumInsured: number }[];
  claims: { id: number; reference: string; status: string; lossDate: string; address: string }[] | null; quotes: QuoteRow[] | null;
  history: { id: number; at: string; who: string | null; action: string; detail: string }[];
};

function Customer() {
  const { id } = useParams<{ id: string }>();
  const { record: c, problem, act } = useRecord<Record>(`/customers/${encodeURIComponent(id)}`, 'This customer does not exist, or your job does not give you access.');
  if (problem) return <main><h1>Customer not available</h1><p className="warn">{problem}</p></main>;
  if (!c) return <main><p className="soft">Loading</p></main>;

  return (
    <main>
      <h1>{c.name}</h1>
      <div className="claim">
        <div>
          <section>
            <h2>Policies</h2>
            {c.policies.length === 0 ? <p>No policy yet.</p> : <div>{c.policies.map(p => (
              <div className="entry" key={p.id}>
                <p><Link href={`/policies/${p.id}`}><strong>{p.insuredItem}</strong></Link></p>
                <p>{p.number}, {period(p)}. <span className={p.state === 'Cancelled' || p.state === 'Ended' ? 'warn' : 'soft'}>{p.state}</span></p>
                <p className="soft">{PRODUCT[p.product]}, insured for {money(p.sumInsured)}</p>
              </div>))}</div>}
            {c.canEdit && <p><Link href={`/customers/${c.id}/quote`} className="main-button">Prepare a quote</Link></p>}
          </section>
          {c.quotes && c.quotes.length > 0 && <section>
            <h2>Quotes</h2>
            <div>{c.quotes.map(q => (
              <div className="entry" key={q.id}>
                <p><Link href={`/quotes/${q.id}`}><strong>{q.address}</strong></Link></p>
                <p>{KIND[q.kind]}, {money(q.premium)} a year. <span className="soft">{q.expired ? 'Out of date' : QUOTE[q.status]}</span></p>
              </div>))}</div>
          </section>}
          {c.claims && <section>
            <h2>Claims</h2>
            {c.claims.length === 0 ? <p>No claims.</p> : <div>{c.claims.map(x => <div className="entry" key={x.id}><p><Link href={`/claims/${x.id}`}><strong>{x.reference}</strong></Link>, {x.address}</p><p>Loss on {day(x.lossDate)}. <span className="soft">{STATUS[x.status]}</span></p></div>)}</div>}
          </section>}
          {c.history.length > 0 && <section>
            <h2>History</h2>
            <ol className="history">{c.history.map(h => <li key={h.id}><strong>{h.action}</strong> <span className="when">{time(h.at)}{h.who && `, ${h.who}`}</span>{h.detail && <p>{h.detail}</p>}</li>)}</ol>
          </section>}
        </div>
        <aside>
          <h2>Contact</h2>
          <dl className="facts" style={{ marginBottom: '1.2rem' }}><dt>Email</dt><dd style={{ overflowWrap: 'anywhere' }}>{c.email}</dd><dt>Phone</dt><dd>{c.phone}</dd></dl>
          {c.canEdit && <Reveal label="Change contact details">{close => (
            <Form key={c.version} button="Save" cancel={close} submit={f => act('', { version: c.version, name: words(f, 'name'), email: words(f, 'email'), phone: words(f, 'phone'), identityChecked: f.has('identity') })}>
              <Text name="name" label="Full name" defaultValue={c.name} /><Text name="email" type="email" label="Email" defaultValue={c.email} /><Text name="phone" type="tel" label="Phone" defaultValue={c.phone} /><Identity />
            </Form>)}</Reveal>}
        </aside>
      </div>
    </main>
  );
}
