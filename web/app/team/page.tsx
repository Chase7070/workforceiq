'use client';

import { Area, Check, Form, Reveal, Text, words } from '@/components/Form';
import Plan from '@/components/Plan';
import DaysAway, { type Away, type Covers } from '@/components/DaysAway';
import Shell from '@/components/Shell';
import Suggest from '@/components/Suggest';
import Tabs from '@/components/Tabs';
import { useRecord } from '@/components/useRecord';
import { day, hours, post, PRODUCT, time, today, type Product, type Suggestions } from '@/lib/api';
import { CONCERN, OUTCOME, planWords, problemDay, type Concern, type Day, type Overtime } from '@/lib/work';

export default function Page() { return <Shell><Team /></Shell>; }

type Person = { id: number; name: string; title: string; department: string; plan: Day[]; claims: number | null; tasks: number; skills: string[] | null };
type Data = {
  people: Person[]; overtime: Overtime[]; concerns: Concern[]; followUps: Concern[]; extra: { employee: string; date: string; hours: number; approved: number }[];
  options: Record<string, { canChange: boolean; people: Suggestions | null }>;
  away: Away[]; covers: Covers; coverage: { product: Product; claims: number; people: { name: string; away: boolean }[] }[] | null;
};

function Team() {
  const { record: t, problem, reload } = useRecord<Data>('/team', 'Your team is not available.');
  const act = async (path: string, body: unknown) => { try { await post(path, body); } finally { await reload(); } };
  if (problem) return <main><h1>My team</h1><p className="warn">{problem}</p></main>;
  if (!t) return <main><p className="soft">Loading</p></main>;
  const requests = t.overtime.length + t.concerns.length;
  const loaded = t.people.filter(p => problemDay(p.plan));
  const claims = t.people.some(p => p.skills);

  return (
    <main>
      <Tabs pages={[['/hours', 'My hours'], ['/team', 'My team']]} />
      <h1>{requests === 0 ? 'Nobody in your team is waiting for you' : requests === 1 ? 'One request is waiting for you' : `${requests} requests are waiting for you`}</h1>

      {t.concerns.map(c => (
        <section className="next" key={c.id}>
          <h2>{c.employee}: {CONCERN.find(k => k[0] === c.kind)?.[1].toLowerCase()}</h2>
          <p><strong>{c.task}</strong>, due {time(c.dueAt)}</p>
          {c.earlier && <p className="pre">{c.earlier.by} answered first: {c.earlier.response}</p>}
          <p className="pre">{c.details}</p>
          <p className="pre">Suggested change: {c.proposedChange}</p>
          <p className="soft">When this was sent, {hours(c.hoursNeeded)} of work was due by that day and {hours(c.hoursAvailable)} was free.</p>
          <Answer concern={c} options={t.options[c.id]} act={act} />
        </section>))}

      {t.overtime.map(o => (
        <section className="next" key={o.id}>
          <h2>{o.employee} asks to work {hours(o.hours)} extra on {day(o.date)}</h2>
          <p className="pre">{o.reason}</p>
          <p className="pre">Other options considered: {o.alternatives}</p>
          {o.task && <p className="soft">For {o.task}</p>}
          <div className="row">
            <Reveal main label="Approve overtime">{close => (
              <Form button="Approve" cancel={close} submit={f => act(`/overtime/${o.id}/decide`, { approve: true, reason: words(f, 'reason'), hours: Number(words(f, 'hours')), from: words(f, 'from') + ':00', to: words(f, 'to') + ':00' })}>
                <Text name="hours" type="number" step="0.25" min="0.25" label="Most hours that may be worked" defaultValue={String(o.hours)} /><div className="pair"><Text name="from" type="time" label="Not before" /><Text name="to" type="time" label="Not after" /></div><Text name="reason" label="Reason" />
              </Form>)}</Reveal>
            <Reveal label="Decline overtime">{close => <Form button="Decline" cancel={close} submit={f => act(`/overtime/${o.id}/decide`, { approve: false, reason: words(f, 'reason') })}><Area name="reason" label="Reason" hint="Say what happens to the work instead." /></Form>}</Reveal>
          </div>
        </section>))}

      <section>
        <h2>{loaded.length === 0 ? 'Planned work fits for everyone' : loaded.length === 1 ? `${loaded[0].name} has too much planned work` : `${loaded.length} people have too much planned work`}</h2>
        <p className="soft">Claim tasks due in the next ten working days against the hours each person has free. This shows where to help. It does not measure anyone’s performance.</p>
        <div className="scroll"><table className="stack">
          <thead><tr><th>Person</th>{claims && <th>Open claims</th>}<th>Open tasks</th><th>Next two weeks</th>{claims && <th>Handles</th>}</tr></thead>
          <tbody>{[...t.people].sort((a, b) => Number(!!problemDay(b.plan)) - Number(!!problemDay(a.plan))).map(p => {
            const over = problemDay(p.plan);
            const gone = t.away.find(a => a.employeeId === p.id && a.now);
            return (
              <tr key={p.id}>
                <td><strong>{p.name}</strong><br /><span className="soft small">{p.title}{gone && <>. <span className="warn">Away until {day(gone.until)}</span></>}</span></td>
                {claims && <td data-label="Open claims">{p.claims ?? ''}</td>}
                <td data-label="Open tasks">{p.tasks}</td>
                <td>{over ? <span className="warn">{hours(over.short)} too much by {day(over.date)}</span> : planWords(p.plan).replace(' in the next two weeks', '')}{(over || p.plan.some(d => d.clash)) && <div style={{ marginTop: '.4rem' }}><Reveal quiet label="Show each day">{close => <><Plan days={p.plan} /><button type="button" className="link" onClick={close}>Hide</button></>}</Reveal></div>}</td>
                {claims && <td>{p.skills && <Skills person={p} act={act} />}</td>}
              </tr>);
          })}</tbody>
        </table></div>
      </section>

      {t.coverage && <section>
        <h2>Who handles which insurance</h2>
        <p className="soft">Claims Officers in the whole department. New claims go to them first.</p>
        <ul className="list">{t.coverage.map(c => {
          const here = c.people.filter(p => !p.away);
          return (
            <li key={c.product}>
              <strong>{PRODUCT[c.product]}</strong>, {c.claims} open {c.claims === 1 ? 'claim' : 'claims'}
              <p>{c.people.map(p => p.name + (p.away ? ' (away)' : '')).join(', ')}</p>
              {c.people.length === 0 ? <p className="warn">Nobody handles these claims.</p> : c.people.length === 1 ? <p className="warn">Only {c.people[0].name} handles these claims. Plan for the days {c.people[0].name.split(' ')[0]} is not here.</p>
                : here.length === 0 ? <p className="warn">Everyone who handles these claims is away today.</p> : here.length === 1 && <p className="warn">Only {here[0].name} is at work today.</p>}
            </li>);
        })}</ul>
      </section>}

      <section>
        <h2>Days away</h2>
        <DaysAway away={t.away} covers={t.covers} people={t.people} act={act} />
      </section>

      {t.extra.length > 0 && <section>
        <h2>Extra hours without approval</h2>
        <p className="soft">The hours stay on record either way. Talk to the person about the workload and what needs to change.</p>
        <ul className="list">{t.extra.map((x, n) => <li key={n}>{x.employee}, {day(x.date)}: {hours(x.hours)} extra, {x.approved > 0 ? `${hours(x.approved)} approved` : 'none approved'}</li>)}</ul>
      </section>}

      {t.followUps.length > 0 && <section>
        <h2>Check again</h2>
        <ul className="list">{t.followUps.map(c => <li key={c.id}><strong>{day(c.reviewOn!)}</strong>, {c.employee}: {c.task}<p className="soft">{OUTCOME[c.outcome!]}. {c.response}</p></li>)}</ul>
      </section>}
    </main>
  );
}

/** Which claims someone usually gets. It guides new work and never changes what they may approve. */
function Skills({ person, act }: { person: Person; act: (path: string, body: unknown) => Promise<void> }) {
  const names = Object.entries(PRODUCT).filter(([k]) => person.skills!.includes(k)).map(([, v]) => v);
  return <>{names.join(', ')}<br /><Reveal quiet label="Change">{close => (
    <Form button="Save" cancel={close} submit={f => act(`/team/${person.id}/skills`, { products: Object.keys(PRODUCT).filter(k => f.has(k)) })}>
      {Object.entries(PRODUCT).map(([k, v]) => <Check key={k} name={k} label={v} on={person.skills!.includes(k)} />)}
    </Form>)}</Reveal></>;
}

function Answer({ concern, options, act }: { concern: Concern; options: Data['options'][string]; act: (part: string, body: unknown) => Promise<void> }) {
  const send = (outcome: string, more: (f: FormData) => object) => (f: FormData) => act(`/concerns/${concern.id}/answer`, { outcome, response: words(f, 'response'), reviewOn: words(f, 'review') || null, ...more(f) });
  const reply = <><Area name="response" label="Your answer and the reasons" /><Text name="review" type="date" label="Check again on" hint="Leave empty if there is no need" min={today()} required={false} /></>;
  return (
    <div className="row">
      {options.canChange && <Reveal main label="Move the due day">{close => <Form button="Move it and answer" cancel={close} submit={send('Rescheduled', f => ({ dueOn: words(f, 'due') }))}><Text name="due" type="date" label="New due day" min={today()} />{reply}</Form>}</Reveal>}
      {options.people && options.people.people.length > 0 && <Reveal label="Give it to someone else">{close => <Form button="Reassign and answer" cancel={close} submit={send('Reassigned', f => ({ employeeId: Number(words(f, 'to')) }))}><Suggest from={options.people!} label="Who takes it?" />{reply}</Form>}</Reveal>}
      <Reveal label="Keep it as it is">{close => <Form button="Send answer" cancel={close} submit={send('NoChange', () => ({}))}>{reply}</Form>}</Reveal>
    </div>
  );
}
