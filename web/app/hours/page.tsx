'use client';

import { Choice, Form, Reveal, Text, words } from '@/components/Form';
import Shell from '@/components/Shell';
import Tabs from '@/components/Tabs';
import { useRecord } from '@/components/useRecord';
import { MyWeek, type Week } from './MyWeek';
import { clock, day, duration, post } from '@/lib/api';

export default function Page() { return <Shell><Hours /></Shell>; }

type Entry = { id: number; date: string; start: string; finish: string; breakMinutes: number; minutes: number; claimId: number | null; claim: string | null; note: string; recordedLate: boolean; correctionReason: string; replaced: boolean };
type Data = { today: string; entries: Entry[]; claims: { id: number; reference: string; address: string }[] };

function Hours() {
  const { record: h, problem, act, reload } = useRecord<Data>('/hours', 'Your hours are not available.');
  const { record: week, problem: weekProblem, reload: reloadWeek } = useRecord<Week>('/week', 'Your plan is not available.');
  if (problem || weekProblem) return <main><h1>Hours</h1><p className="warn">{problem || weekProblem}</p></main>;
  if (!h || !week) return <main><p className="soft">Loading</p></main>;

  const fields = (e?: Entry) => <>
    <Text name="date" type="date" label="Day" defaultValue={e?.date ?? h.today} max={h.today} />
    <div className="pair"><Text name="start" type="time" label="Start" defaultValue={e && clock(e.start)} /><Text name="finish" type="time" label="Finish" defaultValue={e && clock(e.finish)} /></div>
    <Text name="pause" type="number" min="0" label="Unpaid break" hint="In minutes" defaultValue={String(e?.breakMinutes ?? 0)} />
    <Choice name="claim" label="Which claim was it for?" options={[['none', 'No claim, general work'], ...h.claims.map(c => [String(c.id), `${c.reference}, ${c.address}`] as [string, string])]} defaultValue={e ? String(e.claimId ?? 'none') : undefined} />
    <Text name="note" label="What did you work on?" defaultValue={e?.note} />
  </>;
  const send = (f: FormData, requestId: string, replacesId?: number) => act('', {
    requestId, date: words(f, 'date'), start: words(f, 'start') + ':00', finish: words(f, 'finish') + ':00', breakMinutes: Number(words(f, 'pause')), note: words(f, 'note'),
    claimId: words(f, 'claim') === 'none' ? null : Number(words(f, 'claim')), replacesId: replacesId ?? null, correctionReason: replacesId ? words(f, 'why') : null,
  }).then(reloadWeek);
  // Recorded time changes the plan, and a changed plan can change what may be recorded.
  const plan = async (path: string, body: unknown) => { try { await post(path, body); } finally { await Promise.all([reload(), reloadWeek()]); } };
  const days = [...new Set(h.entries.map(e => e.date))];

  return (
    <main>
      {week.hasTeam && <Tabs pages={[['/hours', 'My hours'], ['/team', 'My team']]} />}
      <h1>Hours</h1>
      <p className="soft" style={{ margin: '.7rem 0 1.6rem', maxWidth: '62ch' }}>Record the time you worked, ideally by the end of the next working day. Time on a claim counts towards what it cost to handle.</p>
      <Reveal main label="Record time">{close => <Form button="Save time" cancel={close} submit={(f, id) => send(f, id)}>{fields()}</Form>}</Reveal>
      <MyWeek w={week} act={plan} />
      <section>
        <h2>Recorded in the last 60 days</h2>
        {days.length === 0 && <p>Nothing recorded yet.</p>}
        <div>{days.map(d => {
          const entries = h.entries.filter(e => e.date === d);
          return (
            <div className="entry" key={d}>
              <p><strong>{day(d)}</strong>, {duration(entries.filter(e => !e.replaced).reduce((sum, e) => sum + e.minutes, 0))}</p>
              {entries.map(e => (
                <div key={e.id} style={{ marginTop: '.7rem' }}>
                  <p className={e.replaced ? 'soft' : undefined}>{clock(e.start)} to {clock(e.finish)}, {duration(e.minutes)}{e.claim && `, ${e.claim}`}{e.replaced && ', replaced'}{!e.replaced && e.recordedLate && <span className="soft">, added late</span>}</p>
                  <p className="soft">{e.note}{e.correctionReason && ` Corrected: ${e.correctionReason}`}</p>
                  {!e.replaced && <div style={{ marginTop: '.4rem' }}><Reveal quiet label="Correct this">{close => <Form button="Save correction" cancel={close} submit={(f, id) => send(f, id, e.id)}>{fields(e)}<Text name="why" label="Why does it change?" /></Form>}</Reveal></div>}
                </div>))}
            </div>);
        })}</div>
      </section>
    </main>
  );
}
