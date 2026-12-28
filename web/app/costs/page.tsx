'use client';

import Link from 'next/link';
import { useState } from 'react';
import { amount, Choice, Form, Money, Reveal, Text, words } from '@/components/Form';
import Chart from '@/components/Chart';
import Shell from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { money, month, post, time } from '@/lib/api';

export default function Page() { return <Shell><Costs /></Shell>; }

type Department = { id: number; name: string; budgetId: number | null; budget: number | null; staff: number; fees: number; total: number; left: number | null; waiting: number };
type Data = {
  month: string; current: string; earliest: string; ahead: { month: string; budgets: { departmentId: number; id: number }[] }[] | null; canSetBudget: boolean; departments: Department[]; months: { month: string; staff: number; fees: number; budget: number | null }[];
  budgets: { id: number; department: string; from: string; monthly: number; reason: string; setBy: string; setAt: string }[];
  claims: { rows: { id: number; reference: string; address: string; staff: number; fees: number; total: number; paid: number }[]; hidden: number; hiddenTotal: number } | null;
};

const step = (from: string, n: number) => { const d = new Date(from + 'T12:00:00Z'); d.setUTCMonth(d.getUTCMonth() + n); return d.toISOString().slice(0, 10); };

function Costs() {
  const [chosen, setChosen] = useState('');
  const { record: c, problem, reload } = useRecord<Data>('/costs' + (chosen && `?month=${chosen}`), 'Costs are not available.');
  if (problem) return <main><h1>Costs</h1><p className="warn">{problem}</p></main>;
  if (!c) return <main><p className="soft">Loading</p></main>;
  const over = c.departments.filter(d => d.left != null && d.left < 0);
  const waiting = c.departments.reduce((sum, d) => sum + d.waiting, 0);

  return (
    <main>
      <h1>Costs in {month(c.month)}</h1>
      <p className="soft" style={{ margin: '.7rem 0 1.2rem', maxWidth: '64ch' }}>Recorded staff time at standard rates, plus approved supplier fees. Settlements paid to customers are not a cost of running a department, so they are not in these totals.</p>
      <div className="row">{c.month > c.earliest && <button type="button" className="plain-button" onClick={() => setChosen(step(c.month, -1))}>Month before</button>}{c.month !== c.current && <button type="button" className="plain-button" onClick={() => setChosen(step(c.month, 1))}>Month after</button>}</div>

      <section>
        <h2>{over.length > 0 ? `${over.map(d => d.name).join(' and ')} ${over.length === 1 ? 'is' : 'are'} over budget` : 'Departments'}</h2>
        <table className="stack named">
          <thead><tr><th>Department</th><th className="number">Budget</th><th className="number">Staff time</th><th className="number">Supplier fees</th><th className="number">Total</th><th className="number">Left</th></tr></thead>
          <tbody>{c.departments.map(d => (
            <tr key={d.id}>
              <td><strong>{d.name}</strong></td>
              <td className="number" data-name="Budget">{d.budget == null ? <span className="soft">Not set</span> : money(d.budget)}</td><td className="number" data-name="Staff time">{money(d.staff)}</td><td className="number" data-name="Supplier fees">{money(d.fees)}</td>
              <td className="number" data-name="Total">{money(d.total)}</td><td className="number" data-name="Left">{d.left == null ? <span className="soft">No budget</span> : d.left < 0 ? <span className="warn">{money(-d.left)} over</span> : money(d.left)}</td>
            </tr>))}</tbody>
        </table>
        {waiting > 0 && <p>{money(waiting)} in supplier fees is still waiting for approval and is not counted yet.</p>}
        {c.canSetBudget && c.ahead && <Reveal label="Set a budget">{close => (
          <Form button="Save budget" cancel={close} submit={async f => { const id = Number(words(f, 'department')); const from = words(f, 'from'); await post('/budgets', { departmentId: id, from, monthly: amount(f, 'monthly'), reason: words(f, 'reason'), replacesId: c.ahead!.find(m => m.month === from)!.budgets.find(b => b.departmentId === id)?.id ?? null }).finally(reload); }}>
            <Choice name="department" label="Department" options={c.departments.map(d => [String(d.id), d.budget == null ? `${d.name}, not set yet` : `${d.name}, now ${money(d.budget)}`])} />
            <Choice name="from" label="From" options={c.ahead!.map(m => [m.month, month(m.month)])} defaultValue={c.month} />
            <Money name="monthly" label="Monthly budget" hint="Applies from that month until the next change" /><Text name="reason" label="Reason" />
          </Form>)}</Reveal>}
      </section>

      {c.claims && <section>
        <h2>Claims that cost most to handle</h2>
        {c.claims.rows.length === 0 ? <p>No handling costs on claims you can open this month.</p> : <table className="stack named">
          <thead><tr><th>Claim</th><th className="number">Staff time</th><th className="number">Supplier fees</th><th className="number">Handling cost</th><th className="number">Settlement paid</th></tr></thead>
          <tbody>{c.claims.rows.map(x => <tr key={x.id}><td><Link href={`/claims/${x.id}`}>{x.reference}</Link><br /><span className="soft small">{x.address}</span></td><td className="number" data-name="Staff time">{money(x.staff)}</td><td className="number" data-name="Supplier fees">{money(x.fees)}</td><td className="number" data-name="Handling cost">{money(x.total)}</td><td className="number" data-name="Settlement paid">{money(x.paid)}</td></tr>)}</tbody>
        </table>}
        {c.claims.hidden > 0 && <p className="soft">{c.claims.hidden === 1 ? 'One more claim' : `${c.claims.hidden} more claims`} cost {money(c.claims.hiddenTotal)} to handle. Finance sees the details once Claims approves a settlement.</p>}
      </section>}

      <section>
        <h2>Up to six months back</h2>
        <Chart data={{ title: 'Spent against the budget', kind: 'columns', unit: 'money', labels: c.months.map(m => month(m.month).replace(/^(\w{3})\w* \d\d/, '$1 ')), series: [{ name: 'Budget', values: c.months.map(m => m.budget ?? 0) }, { name: 'Spent', values: c.months.map(m => m.staff + m.fees) }], note: 'Only departments you can see. The current month is not finished.' }} />
        <table className="stack named"><thead><tr><th>Month</th><th className="number">Budget</th><th className="number">Staff time</th><th className="number">Supplier fees</th><th className="number">Total</th></tr></thead>
          <tbody>{[...c.months].reverse().filter(m => m.month === c.month || m.staff + m.fees > 0 || m.budget != null).map(m => <tr key={m.month}><td>{month(m.month)}</td><td className="number" data-name="Budget">{m.budget == null ? <span className="soft">Not set</span> : money(m.budget)}</td><td className="number" data-name="Staff time">{money(m.staff)}</td><td className="number" data-name="Supplier fees">{money(m.fees)}</td><td className="number" data-name="Total">{money(m.staff + m.fees)}</td></tr>)}</tbody></table>
      </section>

      {c.budgets.length > 0 && <section>
        <h2>Budget changes</h2>
        <div>{c.budgets.map(b => <div className="entry" key={b.id}><p><strong>{b.department}</strong>, {money(b.monthly)} a month from {month(b.from)}</p><p>{b.reason}</p><p className="soft">{b.setBy}, {time(b.setAt)}</p></div>)}</div>
      </section>}
    </main>
  );
}
