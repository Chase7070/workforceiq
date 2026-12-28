'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { Form, Reveal, Text, words } from '@/components/Form';
import Shell from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { day, money, month, post, time } from '@/lib/api';
import { BATCH, Simulated } from '@/lib/ledger';

export default function Page() { return <Shell><Ledger /></Shell>; }

type Data = {
  closedUntil: string | null; canPrepare: boolean; canClose: string | null; today: string;
  waiting: { kind: string; count: number; amount: number; oldest: string }[];
  batches: { id: number; number: string; status: string; count: number; total: number; upTo: string; preparedBy: string; preparedAt: string; sentBy: string | null }[];
  checks: { code: string; name: string; records: string; inApp: number; posted: number; coming: number; difference: number }[];
  balances: { code: string; name: string; debit: number; credit: number }[];
};

function Ledger() {
  const router = useRouter();
  const { record: l, problem, act } = useRecord<Data>('/ledger', 'The accounts are not available.');
  if (problem && !l) return <main><h1>Accounts</h1><p className="warn">{problem}</p></main>;
  if (!l) return <main><p className="soft">Loading</p></main>;
  const count = l.waiting.reduce((n, w) => n + w.count, 0);
  const wrong = l.checks.filter(c => c.difference !== 0);

  return (
    <main>
      <h1>Accounts</h1>
      <Simulated />
      <p>{l.closedUntil ? <>Closed up to <strong>{day(l.closedUntil)}</strong>. Nothing more can be posted before that day.</> : 'No month is closed yet.'}</p>

      <section>
        <h2>{count === 0 ? 'Nothing is waiting to be sent' : `${count.toLocaleString('en-NZ')} ${count === 1 ? 'journal' : 'journals'} to send`}</h2>
        {count > 0 && <table className="stack named">
          <thead><tr><th>What happened</th><th className="number">Journals</th><th className="number">Amount</th><th>Oldest</th></tr></thead>
          <tbody>{l.waiting.map(w => <tr key={w.kind}><td><strong>{w.kind}</strong></td><td className="number" data-name="Journals">{w.count}</td><td className="number" data-name="Amount">{money(w.amount)}</td><td data-name="Oldest">{day(w.oldest)}</td></tr>)}</tbody>
        </table>}
        <div className="row" style={{ marginTop: '1.2rem' }}>
          {l.canPrepare && count > 0 && <Reveal label="Prepare a batch" main>{close => (
            <Form button="Prepare batch" cancel={close} submit={async f => { const made = await post<{ id: number }>('/ledger', { upTo: words(f, 'upTo') }); router.push(`/ledger/${made.id}`); }}>
              <Text name="upTo" label="Include everything up to" type="date" max={l.today} defaultValue={l.today} hint="Someone else checks the batch before it is sent" />
            </Form>)}</Reveal>}
          {l.canClose && <Reveal label={`Close ${month(l.canClose)}`}>{close => (
            <Form button="Close the month" cancel={close} submit={() => act('/close', { month: l.canClose })}><p>After this, nothing can be posted in {month(l.canClose!)}. It cannot be opened again here.</p></Form>)}</Reveal>}
        </div>
      </section>

      <section>
        <h2>{wrong.length === 0 ? 'The accounts match the claims records' : `${wrong.map(c => c.name).join(' and ')} ${wrong.length === 1 ? 'does' : 'do'} not match`}</h2>
        <table className="stack named">
          <thead><tr><th>Account</th><th className="number">In this app</th><th className="number">Posted</th><th className="number">Not posted yet</th><th className="number">Difference</th></tr></thead>
          <tbody>{l.checks.map(c => <tr key={c.code}><td><strong>{c.name}</strong><br /><span className="soft small">{c.records}</span></td><td className="number" data-name="In this app">{money(c.inApp)}</td><td className="number" data-name="Posted">{money(c.posted)}</td><td className="number" data-name="Not posted yet">{money(c.coming)}</td><td className="number" data-name="Difference">{c.difference === 0 ? 'None' : <span className="warn">{money(Math.abs(c.difference))}</span>}</td></tr>)}</tbody>
        </table>
      </section>

      {l.batches.length > 0 && <section>
        <h2>Latest batches</h2>
        <table className="stack named">
          <thead><tr><th>Batch</th><th>Status</th><th className="number">Journals</th><th className="number">Total</th><th>Prepared</th></tr></thead>
          <tbody>{l.batches.map(b => <tr key={b.id}><td><Link href={`/ledger/${b.id}`}>{b.number}</Link><br /><span className="soft small">Up to {day(b.upTo)}</span></td><td data-name="Status">{b.status === 'Rejected' ? <span className="warn">{BATCH[b.status]}</span> : BATCH[b.status]}</td><td className="number" data-name="Journals">{b.count}</td><td className="number" data-name="Total">{money(b.total)}</td><td data-name="Prepared">{b.preparedBy}<br /><span className="soft small">{time(b.preparedAt)}</span></td></tr>)}</tbody>
        </table>
      </section>}

      <section>
        <h2>Balances from posted batches</h2>
        <table className="stack named">
          <thead><tr><th>Account</th><th className="number">Debit</th><th className="number">Credit</th></tr></thead>
          <tbody>{l.balances.map(a => <tr key={a.code}><td>{a.code} {a.name}</td><td className="number" data-name="Debit">{a.debit > 0 && money(a.debit)}</td><td className="number" data-name="Credit">{a.credit > 0 && money(a.credit)}</td></tr>)}
            <tr><td><strong>Total</strong></td><td className="number" data-name="Debit"><strong>{money(l.balances.reduce((n, a) => n + a.debit, 0))}</strong></td><td className="number" data-name="Credit"><strong>{money(l.balances.reduce((n, a) => n + a.credit, 0))}</strong></td></tr></tbody>
        </table>
        <p className="soft">This app does not collect premiums from customers, so the amount they owe only grows. Salaries and tax are not included either.</p>
      </section>
    </main>
  );
}
