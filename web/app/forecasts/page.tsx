'use client';

import Link from 'next/link';
import Shell from '@/components/Shell';

export default function Page() { return <Shell><Forecasts /></Shell>; }

const IDEAS: [string, string, string][] = [
  ['How many claims to expect', 'A range for each of the next few weeks, so managers can plan who is available.', 'Two or more years of daily claims, plus weather warnings. The first test is whether it beats last year’s number for the same week.'],
  ['What a new claim may cost', 'A first range for the reserve on the day a claim is registered.', 'Closed claims with their final cost. The estimate would never change who may approve a settlement.'],
  ['Which tasks may run late', 'A warning before the due time, based on the remaining hours and earlier tasks of the same kind.', 'Finished tasks with their due and finish times. It would describe the task, not rate the person.'],
];

function Forecasts() {
  return (
    <main>
      <h1>Forecasts</h1>
      <p className="note"><strong>Not built yet.</strong> This page only describes what machine learning could add here. Nothing in this app is predicted today.</p>
      <p>The demo data is invented by a program. A model trained on it would only learn the rules of that program, so it could not show whether a forecast works.</p>
      {IDEAS.map(([name, use, needs]) => <section key={name}><h2>{name}</h2><p>{use}</p><p className="soft">Needed first: {needs}</p></section>)}
      <p style={{ marginTop: '2rem' }}>Until then, <Link href="/reports">Reports</Link> shows what really happened over the last twelve months.</p>
    </main>
  );
}
