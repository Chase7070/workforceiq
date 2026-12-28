'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import Chart, { type ChartData } from '@/components/Chart';
import Shell, { useMe } from '@/components/Shell';
import Street from '@/components/Street';
import type { Day } from '@/lib/work';
import { day, get, hours, lastDay, money, time, type TaskRow } from '@/lib/api';

export default function Page() { return <Shell><Work /></Shell>; }

type Referral = { id: number; reference: string; customer: string; address: string; startsOn: string; reasons: string[] };
type Renewal = { id: number; number: string; customer: string; address: string; endsOn: string };
type WaitingFee = { id: number; claimId: number; claim: string; address: string; supplier: string; description: string; amount: number; recordedBy: string };
type Tasks = { mine: TaskRow[]; team: TaskRow[]; quotes: Referral[]; renewals: { total: number; rows: Renewal[] }; fees: WaitingFee[]; requests: number; overload: Day | null };

type Home = { figures: { name: string; value: string; note: string; link: string | null }[]; charts: ChartData[] };

function Work() {
  const me = useMe();
  const [tasks, setTasks] = useState<Tasks | null>(null);
  const [home, setHome] = useState<Home | null>(null);
  const [problem, setProblem] = useState('');
  useEffect(() => { get<Tasks>('/tasks').then(setTasks).catch(e => setProblem(e.message)); get<Home>('/home').then(setHome).catch(e => setProblem(e.message)); }, []);
  const count = (tasks?.mine.length ?? 0) + (tasks?.quotes.length ?? 0) + (tasks?.renewals.total ?? 0) + (tasks?.fees.length ?? 0) + (tasks?.requests ?? 0);
  const registers = me.position === 'CustomerServiceOfficer';

  const charts = home && home.charts.length > 0 && <section><h2>How it is going</h2><div className="charts">{home.charts.map(c => <Chart key={c.title} data={c} />)}</div></section>;

  return (
    <>
      <div className="band">
        <h1>{!tasks ? 'Your work' : count === 0 ? 'Nothing is waiting for you' : count === 1 ? 'One thing is waiting for you' : `${count} things are waiting for you`}</h1>
        {registers && <p className="row"><Link href="/claims/new" className="main-button">Register a claim</Link><Link href="/customers" className="plain-button">Find a customer</Link></p>}
        <Street />
      </div>
      <main>
        {problem && <p className="warn" role="alert">{problem}</p>}
        {home && home.figures.length > 0 && <ul className="tiles">{home.figures.map(f => <li key={f.name}><span>{f.link ? <Link href={f.link}>{f.name}</Link> : f.name}</span><strong>{f.value}</strong><span className="soft small">{f.note}</span></li>)}</ul>}
        {tasks && <>
          {tasks.overload && <section className="next"><h2>Your work does not fit by {day(tasks.overload.date)}</h2><p>There is {hours(tasks.overload.short)} more due than you have free. <Link href="/hours">See your week and ask for a change</Link></p></section>}
          {tasks.requests > 0 && <section><h2>Requests from your team</h2><p><Link href="/team">{tasks.requests === 1 ? 'Answer one request' : `Answer ${tasks.requests} requests`}</Link> about workload or overtime</p></section>}
          {tasks.quotes.length > 0 && <section><h2>Quotes that need an underwriter</h2>
            <ul className="list">{tasks.quotes.map(q => <li key={q.id}><Link href={`/quotes/${q.id}`} className="title">{q.address}</Link><p>{q.reasons.join(' ')}</p><p className="soft small">{q.reference} for {q.customer}</p></li>)}</ul></section>}
          {tasks.renewals.total > 0 && <section><h2>Policies that end soon</h2>
            <ul className="list">{tasks.renewals.rows.map(p => <li key={p.id}><Link href={`/policies/${p.id}`} className="title">{p.address}</Link><p>{p.customer}, {p.number}</p><p className="soft small">Last day of cover {lastDay(p.endsOn)}</p></li>)}</ul>{tasks.renewals.total > tasks.renewals.rows.length && <p><Link href="/renewals">See all {tasks.renewals.total}</Link></p>}</section>}
          {tasks.fees.length > 0 && <section><h2>Supplier fees to approve</h2>
            <ul className="list">{tasks.fees.map(f => <li key={f.id}><Link href={`/claims/${f.claimId}`} className="title">{f.supplier}, {money(f.amount)}</Link><p>{f.description}</p><p className="soft small">{f.claim}, {f.address}. Recorded by {f.recordedBy}</p></li>)}</ul></section>}
          {tasks.mine.length > 0 && <section><h2>Your tasks</h2><List rows={tasks.mine} /></section>}
          {count === 0 && !registers && (me.seesClaims ? <p>New work appears here when a claim needs you. You can also look through <Link href="/claims">all claims</Link>.</p>
            : me.seesQuotes ? <p>Quotes that need your decision appear here. You can also look through <Link href="/quotes">all quotes</Link>.</p>
            : <p>Your job looks after the system. It does not include claims, quotes or customers.</p>)}
          {charts}
          {tasks.team.length > 0 && <section><h2>Your team&apos;s tasks</h2><List rows={tasks.team.slice(0, 8)} who />{tasks.team.length > 8 && <p className="soft">The first 8 of {tasks.team.length}, ordered by due time. <Link href="/claims">All claims</Link></p>}</section>}
        </>}
      </main>
    </>
  );
}

function List({ rows, who }: { rows: TaskRow[]; who?: boolean }) {
  return (
    <ul className="list">
      {rows.map(t => (
        <li key={t.id}>
          <Link href={`/claims/${t.claimId}`} className="title">{t.title}</Link>
          <p>{t.customer}, {t.address}</p>
          <p className="soft small">{who && <>{t.assignee ? `With ${t.assignee}. ` : <span className="warn">Nobody available. </span>}</>}{t.late ? <span className="warn">Was due {time(t.dueAt)}</span> : `Due ${time(t.dueAt)}`}</p>
        </li>
      ))}
    </ul>
  );
}
