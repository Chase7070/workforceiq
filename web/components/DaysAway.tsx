'use client';

import { Choice, Form, Reveal, Text, words } from '@/components/Form';
import { day, today } from '@/lib/api';

export type Away = { id: number; employeeId: number; employee: string; from: string; until: string; now: boolean; cover: string | null; coverAway: boolean; left: number };
export type Covers = Record<string, { id: number; name: string; position: string }[]>;
type Props = { away: Away[]; covers: Covers; act: (path: string, body: unknown) => Promise<void>; people?: { id: number; name: string }[]; me?: number };

/** Whole days away and who covers. Used by each person for themselves, and by a manager for the team. */
export default function DaysAway({ away, covers, act, people, me }: Props) {
  return <>
    {away.length === 0 && <p>{people ? 'Nobody has days away planned.' : 'You have no days away planned.'}</p>}
    {away.map(a => (
      <div className="entry" key={a.id}>
        <p>{people && <><strong>{a.employee}</strong>, </>}{a.from === a.until ? day(a.from) : `${day(a.from)} to ${day(a.until)}`}{a.now && <span className="warn">. Away now</span>}</p>
        <p className="soft">{a.cover && a.coverAway ? `${a.cover} was named to cover but is away on some of these days. Work due then goes to someone else who is at work, or stays if there is nobody.` : a.cover ? `${a.cover} covers.` : 'Nobody was named to cover, so work goes to whoever suits it best.'}</p>
        {a.left > 0 && <p className="warn">{a.left === 1 ? 'One task is' : `${a.left} tasks are`} still with {people ? a.employee : 'you'} for these days.</p>}
        <div className="row" style={{ marginTop: '.4rem' }}>
          {a.left > 0 && <button type="button" className="link" onClick={() => act(`/away/${a.id}/move`, {})}>Move to someone at work</button>}
          <Reveal quiet label="Remove">{close => <Form button="Remove these days" cancel={close} submit={() => act(`/away/${a.id}/cancel`, {})}><p className="soft">Work that has moved already stays where it is.</p></Form>}</Reveal>
        </div>
      </div>))}
    <Reveal label="Add days away">{close => <Add {...{ covers, people, me, close, act }} />}</Reveal>
  </>;
}

function Add({ covers, people, me, close, act }: Omit<Props, 'away'> & { close: () => void }) {
  return (
    <Form button="Save and move the work" cancel={close} submit={async f => {
      const who = me ?? Number(words(f, 'who'));
      const cover = words(f, 'cover');
      if (cover !== 'none' && !covers[who]?.some(c => String(c.id) === cover)) throw new Error('Choose someone with the same job, or the line manager.');
      await act('/away', { employeeId: who, from: words(f, 'from'), until: words(f, 'until'), coverId: cover === 'none' ? null : Number(cover) });
    }}>
      {people && <Choice name="who" label="Who is away?" options={people.map(p => [String(p.id), p.name])} />}
      <div className="pair"><Text name="from" type="date" label="First day" min={today()} /><Text name="until" type="date" label="Last day" min={today()} /></div>
      <Choice name="cover" label="Who covers?" hint="Someone with the same job, or the line manager. They keep their own approval limit." defaultValue="none"
        options={[['none', 'Whoever suits each task best'], ...[...new Map((me ? covers[me] ?? [] : Object.values(covers).flat()).map(c => [c.id, c])).values()].map(c => [String(c.id), `${c.name}, ${c.position}`] as [string, string])]} />
      <p className="soft">Claim tasks due on these days move now. No reason is needed.</p>
    </Form>
  );
}
