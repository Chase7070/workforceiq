import Link from 'next/link';
import { Area, Choice, Form, Reveal, Text, words } from '@/components/Form';
import DaysAway, { type Away, type Covers } from '@/components/DaysAway';
import Plan from '@/components/Plan';
import { useMe } from '@/components/Shell';
import { clock, day, hours, time } from '@/lib/api';
import { CONCERN, OUTCOME, problemDay, type Concern, type Day, type Overtime } from '@/lib/work';

export type Week = {
  today: string; hasTeam: boolean; manager: string | null; plan: Day[]; tasks: { id: number; title: string; dueAt: string; claimId: number; remainingHours: number; late: boolean; concern: boolean }[];
  commitments: { id: number; kind: string; title: string; date: string; start: string; finish: string }[]; extra: { date: string; hours: number; approved: number }[]; overtime: Overtime[]; concerns: Concern[];
  away: Away[]; covers: Covers; covering: { id: number; employee: string; from: string; until: string; clash: boolean }[];
};
type Act = (part: string, body: unknown) => Promise<void>;
const KINDS: [string, string][] = [['Meeting', 'Meeting'], ['Training', 'Training'], ['Leave', 'Leave for part of a day'], ['Other', 'Something else']];
const STATUS: Record<string, string> = { Waiting: 'Waiting for an answer', Approved: 'Approved', Declined: 'Declined', Withdrawn: 'Withdrawn' };

/** The next ten working days: does the work fit, and what to do when it does not. */
export function MyWeek({ w, act }: { w: Week; act: Act }) {
  const me = useMe();
  const over = problemDay(w.plan);
  return <>
    <section className={over ? 'next' : undefined}>
      <h2>{over ? `Your work does not fit by ${day(over.date)}` : 'Your work fits the next two weeks'}</h2>
      {over && <p>There is {hours(over.short)} more due than you have free. {w.manager ? `Tell ${w.manager} below which task is the problem. You do not have to solve it with overtime.` : 'Nobody is above you in this demo, so move or hand over a task yourself.'}</p>}
      <Plan days={w.plan} />
    </section>

    <section>
      <h2>Tasks and the hours left</h2>
      {w.tasks.length === 0 && <p>You have no open claim tasks.</p>}
      {w.tasks.map(t => (
        <div className="entry" key={t.id}>
          <p><Link href={`/claims/${t.claimId}`}><strong>{t.title}</strong></Link></p>
          <p>{hours(t.remainingHours)} left, <span className={t.late ? 'warn' : undefined}>{t.late ? 'was due' : 'due'} {time(t.dueAt)}</span>{t.concern && <span className="soft">. Your manager has your concern about this</span>}</p>
          <div className="row" style={{ marginTop: '.5rem' }}>
            <Reveal quiet label="Change hours left">{close => <Form button="Save" cancel={close} submit={f => act(`/tasks/${t.id}/remaining`, { hours: Number(words(f, 'hours')) })}><Text name="hours" type="number" min="0" step="0.25" label="Hours you still need" defaultValue={String(t.remainingHours)} /></Form>}</Reveal>
            {w.manager && !t.concern && <Reveal quiet label="Raise a concern">{close => (
              <Form button={`Send to ${w.manager}`} cancel={close} submit={f => act('/concerns', { taskId: t.id, kind: words(f, 'kind'), details: words(f, 'details'), proposedChange: words(f, 'change') })}>
                <Choice name="kind" label="What is the problem?" options={CONCERN} /><Area name="details" label="What is happening?" /><Area name="change" label="What would help?" hint="For example a later day, or someone else taking it" />
                <p className="soft">Only you and the managers who answer can read this.</p>
              </Form>)}</Reveal>}
          </div>
        </div>))}
    </section>

    {w.concerns.length > 0 && <section>
      <h2>Your concerns</h2>
      {w.concerns.map(c => (
        <div className="entry" key={c.id}>
          <p><strong>{c.task}</strong>. {c.status === 'Open' ? <span className="warn">Waiting for {c.waitingFor ?? 'a manager'}</span> : c.status === 'Withdrawn' ? <span className="soft">Withdrawn</span> : <span className="soft">{OUTCOME[c.outcome!]}</span>}</p>
          <p className="pre">{c.details}</p>
          {c.response && <p className="pre">{c.answeredBy}: {c.response}</p>}
          <div className="row" style={{ marginTop: '.5rem' }}>
            {c.status === 'Open' && <Reveal quiet label="Withdraw">{close => <Form button="Withdraw this concern" cancel={close} submit={() => act(`/concerns/${c.id}/withdraw`, {})} />}</Reveal>}
            {c.canAppeal && <Reveal quiet label="Ask a more senior manager">{close => <Form button="Ask for a second look" cancel={close} submit={f => act(`/concerns/${c.id}/appeal`, { reason: words(f, 'reason') })}><Area name="reason" label="Why does the answer not solve it?" /></Form>}</Reveal>}
          </div>
        </div>))}
    </section>}

    <section>
      <h2>Meetings and training</h2>
      {w.commitments.map(c => <div className="entry" key={c.id}><p><strong>{day(c.date)}</strong>, {clock(c.start)} to {clock(c.finish)}. {c.title} <button type="button" className="link" onClick={() => act(`/commitments/${c.id}/cancel`, {})}>Remove</button></p></div>)}
      {w.commitments.length === 0 && <p>Nothing planned. Add what takes up working time, so nobody plans claims over it.</p>}
      <Reveal label="Add time that is taken">{close => (
        <Form button="Add" cancel={close} submit={f => act('/commitments', { kind: words(f, 'kind'), title: words(f, 'title'), date: words(f, 'date'), start: words(f, 'start') + ':00', finish: words(f, 'finish') + ':00' })}>
          <Choice name="kind" label="What is it?" options={KINDS} /><Text name="title" label="Short name" hint="Your manager sees the hours, not this name" /><Text name="date" type="date" label="Day" min={w.today} /><div className="pair"><Text name="start" type="time" label="Start" /><Text name="finish" type="time" label="Finish" /></div>
        </Form>)}</Reveal>
    </section>

    <section>
      <h2>Days away</h2>
      {w.covering.map(c => <p key={c.id}>You cover for <strong>{c.employee}</strong>, {day(c.from)} to {day(c.until)}. {c.clash ? 'You are away on some of these days yourself, so work due then goes to someone who is at work, or stays with you if there is nobody.' : 'Your own approval limit still applies.'}</p>)}
      <DaysAway away={w.away} covers={w.covers} me={me.id} act={act} />
    </section>

    <section>
      <h2>Overtime</h2>
      {w.overtime.map(o => (
        <div className="entry" key={o.id}>
          <p><strong>{day(o.date)}</strong>, {hours(o.hours)}. <span className={o.status === 'Waiting' ? 'warn' : 'soft'}>{STATUS[o.status]}</span></p>
          {o.status === 'Approved' && <p>Up to {hours(o.approvedHours!)}, between {clock(o.from!)} and {clock(o.to!)}.</p>}
          {o.decisionReason && <p className="pre">{o.decidedBy}: {o.decisionReason}</p>}
          {o.status === 'Waiting' && <Reveal quiet label="Withdraw">{close => <Form button="Withdraw this request" cancel={close} submit={() => act(`/overtime/${o.id}/withdraw`, {})} />}</Reveal>}
        </div>))}
      {w.extra.length > 0 && <div className="entry"><p><strong>Extra hours you recorded</strong></p><ul>{w.extra.map(x => <li key={x.date}>{day(x.date)}: {hours(x.hours)}, {x.approved > 0 ? `${hours(x.approved)} approved` : 'not approved in advance'}</li>)}</ul><p className="soft">Every hour you worked stays on record, approved or not.</p></div>}
      {w.manager && <Reveal label="Ask for overtime">{close => (
        <Form button={`Send to ${w.manager}`} cancel={close} submit={f => act('/overtime', { date: words(f, 'date'), hours: Number(words(f, 'hours')), reason: words(f, 'reason'), alternatives: words(f, 'other'), taskId: words(f, 'task') === 'none' ? null : Number(words(f, 'task')) })}>
          <p className="soft">Ask before you work the hours.</p>
          <Text name="date" type="date" label="Day" min={w.today} /><Text name="hours" type="number" min="0.25" step="0.25" label="Extra hours" /><Choice name="task" label="For which task?" options={[['none', 'No single task'], ...w.tasks.map(t => [String(t.id), t.title] as [string, string])]} />
          <Area name="reason" label="Why is it needed?" /><Area name="other" label="What else could solve it?" hint="For example a later day or help from someone else" />
        </Form>)}</Reveal>}
    </section>
  </>;
}
