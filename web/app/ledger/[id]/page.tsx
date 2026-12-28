'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useState } from 'react';
import { Form, Reveal, Text, words } from '@/components/Form';
import Shell from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { day, money, time, type Can } from '@/lib/api';
import { BATCH, Simulated } from '@/lib/ledger';

export default function Page() { return <Shell><Batch /></Shell>; }

type Data = {
  id: number; number: string; status: string; count: number; total: number; upTo: string; reply: string; preparedBy: string; preparedAt: string; sentBy: string | null; sentAt: string | null;
  canSend: Can; canCancel: Can; canMove: Can;
  accounts: { code: string; name: string; debit: number; credit: number }[];
  entries: { id: number; kind: string; reference: string; description: string; date: string; postOn: string; debit: string; credit: string; amount: number; claimId: number | null }[];
};

function Batch() {
  const { id } = useParams<{ id: string }>();
  const { record: b, problem, act } = useRecord<Data>(`/ledger/${id}`, 'There is no such batch, or you cannot open it.');
  const [shown, setShown] = useState(50);
  if (problem && !b) return <main><h1>Batch</h1><p className="warn">{problem}</p></main>;
  if (!b) return <main><p className="soft">Loading</p></main>;

  return (
    <main>
      <p><Link href="/ledger">Accounts</Link></p>
      <h1>{b.number}</h1>
      <Simulated />
      <p><strong>{BATCH[b.status]}.</strong> {b.count} {b.count === 1 ? 'journal' : 'journals'} up to {day(b.upTo)}, {money(b.total)} in total. Prepared by {b.preparedBy}, {time(b.preparedAt)}.{b.sentBy && b.sentAt && <> {b.status === 'Checking' || b.status === 'Cancelled' ? 'Last sent by' : 'Sent by'} {b.sentBy}, {time(b.sentAt)}.</>}</p>
      {b.reply && <p className={b.status === 'Rejected' ? 'warn' : undefined}>{b.status === 'Cancelled' ? 'Reason: ' : b.status === 'Checking' ? 'Reply to the last attempt: ' : 'Reply: '}{b.reply}</p>}

      <div className="row" style={{ margin: '1.2rem 0' }}>
        {b.canMove.allowed && <Reveal label="Move the late journals" main>{close => <Form button="Move and ask for a check" cancel={close} submit={() => act('/move', {})}><p>Journals from a closed month will count on the first open day. Their own date stays on the record.</p></Form>}</Reveal>}
        {b.canSend.allowed && <Reveal label="Check and send" main>{close => <Form button="Send to the simulated accounts" cancel={close} submit={() => act('/send', {})}><p>Debit and credit are both {money(b.total)}.</p></Form>}</Reveal>}
        {b.canCancel.allowed && <Reveal label="Cancel this batch">{close => <Form button="Cancel the batch" submit={f => act('/cancel', { text: words(f, 'reason') })} cancel={close}><Text name="reason" label="Reason" hint="The journals go back to waiting" /></Form>}</Reveal>}
      </div>
      {b.status === 'Checking' && !b.canSend.allowed && <p className="soft">{b.canSend.why}</p>}

      {b.entries.length > 0 && <>
        <section>
          <h2>By account</h2>
          <table className="stack named">
            <thead><tr><th>Account</th><th className="number">Debit</th><th className="number">Credit</th></tr></thead>
            <tbody>{b.accounts.map(a => <tr key={a.code}><td>{a.code} {a.name}</td><td className="number" data-name="Debit">{a.debit > 0 && money(a.debit)}</td><td className="number" data-name="Credit">{a.credit > 0 && money(a.credit)}</td></tr>)}</tbody>
          </table>
        </section>
        <section>
          <h2>Journals</h2>
          <table className="stack named">
            <thead><tr><th>Date</th><th>What happened</th><th>Reference</th><th>Debit</th><th>Credit</th><th className="number">Amount</th></tr></thead>
            <tbody>{b.entries.slice(0, shown).map(e => <tr key={e.id}><td>{day(e.date)}{e.postOn !== e.date && <><br /><span className="soft small">Counts on {day(e.postOn)}</span></>}</td><td data-name="What happened">{e.kind}<br /><span className="soft small">{e.description}</span></td><td data-name="Reference">{e.claimId ? <Link href={`/claims/${e.claimId}`}>{e.reference}</Link> : e.reference}</td><td data-name="Debit">{e.debit}</td><td data-name="Credit">{e.credit}</td><td className="number" data-name="Amount">{money(e.amount)}</td></tr>)}</tbody>
          </table>
          {b.entries.length > shown && <p style={{ marginTop: '1rem' }}><button type="button" className="plain-button" onClick={() => setShown(shown + 200)}>Show more</button></p>}
        </section>
      </>}
    </main>
  );
}
