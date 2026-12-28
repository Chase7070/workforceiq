'use client';

import { useState } from 'react';
import Link from 'next/link';
import Chart, { type ChartData } from '@/components/Chart';
import Shell from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { day } from '@/lib/api';

export default function Page() { return <Shell><Reports /></Shell>; }

type Data = {
  from: string; to: string; today: string; before: { from: string; to: string }; parts: { title: string; figures: { name: string; value: string; before: string | null; counts: string; detail: string | null }[] }[];
  steps: { step: string; finished: number; days: number; late: number }[];
};

function Reports() {
  const charts = useRecord<{ charts: ChartData[] }>('/reports/charts', 'The charts are not available.');
  const [query, setQuery] = useState('');
  const { record: r, problem } = useRecord<Data>('/reports' + query, 'Reports are not available.');
  const show = (event: React.FormEvent<HTMLFormElement>) => { event.preventDefault(); const f = new FormData(event.currentTarget); setQuery(`?from=${f.get('from')}&to=${f.get('to')}`); };
  return (
    <main>
      <h1>{r ? `${day(r.from)} to ${day(r.to)}` : 'Report'}</h1>
      <form className="row" style={{ margin: '1.4rem 0', alignItems: 'end' }} onSubmit={show} key={r ? r.from + r.to : 'none'}>
        <div><label htmlFor="from">From</label><input id="from" name="from" type="date" required defaultValue={r?.from} max={r?.today} /></div>
        <div><label htmlFor="to">To</label><input id="to" name="to" type="date" required defaultValue={r?.to} max={r?.today} /></div>
        <button className="plain-button">Show this period</button>
      </form>
      {problem && <p className="warn" role="alert">{problem} {query && <button type="button" className="link" onClick={() => setQuery('')}>Show the last 30 days</button>}</p>}
      {r && <>
        <p className="soft">Open a figure to see the records behind it. Compared with the same number of days before, {day(r.before.from)} to {day(r.before.to)}.</p>
        {r.parts.map(p => (
          <section key={p.title}>
            <h2>{p.title}</h2>
            <table className="stack named figures">
              <thead><tr><th>Figure</th><th>This period</th><th>Before</th><th>What it counts</th></tr></thead>
              <tbody>{p.figures.map(f => <tr key={f.name}><td><strong>{f.detail ? <Link href={`/reports/records?what=${f.detail}&from=${r.from}&to=${r.to}`}>{f.name}</Link> : f.name}</strong></td><td data-name="This period">{f.value}</td><td data-name="Before">{f.before ?? <span className="soft">Today only</span>}</td><td className="soft">{f.counts}</td></tr>)}</tbody>
            </table>
          </section>))}
        <section>
          <h2>Where claims wait longest</h2>
          {r.steps.length === 0 ? <p>No claim tasks were finished in this period.</p> : <table className="stack named">
            <thead><tr><th>Step</th><th className="number">Average days</th><th className="number">Finished</th><th className="number">Finished late</th></tr></thead>
            <tbody>{r.steps.map(s => <tr key={s.step}><td>{s.step}</td><td className="number" data-name="Average days">{s.days.toFixed(1)}</td><td className="number" data-name="Finished">{s.finished}</td><td className="number" data-name="Finished late">{s.late}</td></tr>)}</tbody>
          </table>}
          <p className="soft">From the moment a task starts until it is finished, for the people in this report.</p>
        </section>
        <section><h2>The last twelve months</h2>{charts.problem && <p className="warn">{charts.problem}</p>}<div className="charts">{charts.record?.charts.map(c => <Chart key={c.title} data={c} />)}</div></section>
      </>}
    </main>
  );
}
