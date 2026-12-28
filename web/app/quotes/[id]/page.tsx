'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { Area, Choice, Form, Reveal, Text, words } from '@/components/Form';
import Identity from '@/components/Identity';
import Shell from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { CONSTRUCTION, day, FLOOD, KIND, lastDay, money, OCCUPANCY, PRODUCT, QUOTE, time, type Quote } from '@/lib/api';

export default function Page() { return <Shell><QuotePage /></Shell>; }

const say = (options: [string, string][], value: string) => options.find(o => o[0] === value)?.[1] ?? value;

function QuotePage() {
  const { id } = useParams<{ id: string }>();
  const { record: q, problem, act } = useRecord<Quote>(`/quotes/${encodeURIComponent(id)}`, 'This quote does not exist, or your job does not give you access.');
  if (problem) return <main><h1>Quote not available</h1><p className="warn">{problem}</p></main>;
  if (!q) return <main><p className="soft">Loading</p></main>;

  return (
    <main>
      <p className="soft">{q.reference}, {KIND[q.kind].toLowerCase()}</p>
      <h1>{q.insuredItem}</h1>
      <p style={{ marginTop: '.5rem', fontSize: '1.15rem' }}>{q.outdated ? <span className="warn">Out of date</span> : QUOTE[q.status]}</p>

      <div className="claim">
        <div>
          {q.canDecide.allowed && <Decide q={q} act={act} />}
          {q.status === 'Referred' && !q.outdated && !q.canDecide.allowed && <section className="next">
            <h2>Waiting for an underwriter</h2>
            <p>{q.waitingFor.length ? `${q.waitingFor.join(' or ')} can decide this.` : 'Nobody with a high enough limit is available right now.'} Do not tell the customer they are covered yet.</p>
          </section>}
          {q.canAccept.allowed && <section className="next">
            <h2>Offer this to the customer</h2>
            <p>{q.kind === 'Change' ? 'The policy only changes once the customer agrees.' : 'There is no cover until the customer agrees.'} The offer is open until {day(q.validUntil!)}.</p>
            <Form button={q.kind === 'New' ? 'Customer agrees, issue the policy' : q.kind === 'Renewal' ? 'Customer agrees, renew the policy' : 'Customer agrees, change the policy'} submit={f => act('/accept', { identityChecked: f.has('identity'), note: words(f, 'note') })}>
              <Text name="note" label="How did the customer agree?" hint="For example by phone today" /><Identity />
            </Form>
          </section>}
          {q.outdated && <section className="next"><h2>This quote can no longer be used</h2><p>{q.outdated}</p><p><Link href={q.policy ? `/policies/${q.policy.id}` : `/customers/${q.customer.id}`}>{q.policy ? 'Open the policy as it is now' : 'Open the customer'}</Link></p></section>}
          {q.status === 'Accepted' && q.policy && <section className="next"><h2>{q.kind === 'New' ? 'Policy issued' : q.kind === 'Renewal' ? 'Policy renewed' : 'Policy changed'}</h2><p><Link href={`/policies/${q.policy.id}`}>Open {q.policy.number}</Link></p><p>{q.closingNote}</p></section>}
          {q.status === 'Withdrawn' && <section className="next"><h2>Quote withdrawn</h2><p className="pre">{q.closingNote}</p></section>}

          <section>
            <h2>Price for a year</h2>
            <p className="amount">{money(q.premium)}</p>
            <table style={{ maxWidth: 560 }}><tbody>{q.lines.map(l => <tr key={l.label}><td>{l.label}</td><td className="number">{l.amount < 0 ? `-${money(-l.amount)}` : money(l.amount)}</td></tr>)}</tbody></table>
            {q.adjustment != null && <p>{q.adjustment === 0 ? 'The price for the rest of this year stays the same.' : `For the rest of this year the customer ${q.adjustment > 0 ? 'pays' : 'gets back'} ${money(Math.abs(q.adjustment))}. No money is collected in this demo.`}</p>}
          </section>
          {q.conditions && <section><h2>Conditions</h2><p className="pre">{q.conditions}</p></section>}
          {(q.referralReasons.length > 0 || q.decidedBy) && <section>
            <h2>Underwriting</h2>
            {q.referralReasons.length > 0 && <><p>A person had to look at this because:</p><ul style={{ paddingLeft: '1.2rem', listStyle: 'disc' }}>{q.referralReasons.map(r => <li key={r}>{r}</li>)}</ul></>}
            {q.decidedBy && <div className="entry"><p><strong>{q.status === 'Declined' ? 'Declined' : 'Cover offered'}</strong> by {q.decidedBy}, {time(q.decidedAt!)}{q.delegationReference && ` under ${q.delegationReference}`}</p><p className="pre">{q.decisionReason}</p></div>}
          </section>}
          {q.canWithdraw.allowed && <section><Reveal label="Withdraw this quote">{close => <Form button="Withdraw" cancel={close} submit={f => act('/withdraw', { text: words(f, 'text') })}><Text name="text" label="Reason" /></Form>}</Reveal></section>}
        </div>
        <aside>
          <h2>What the price is based on</h2>
          <dl className="facts">
            <dt>Customer</dt><dd><Link href={`/customers/${q.customer.id}`}>{q.customer.name}</Link></dd>
            <dt>Insurance</dt><dd>{PRODUCT[q.product]}</dd><dt>Sum insured</dt><dd>{money(q.sumInsured)}</dd><dt>Excess</dt><dd>{money(q.excess)}</dd>
            <dt>Cover</dt><dd>{day(q.startsOn)} to {lastDay(q.endsOn)}</dd>
            {q.product === 'Car' ? <>
              <dt>Youngest driver</dt><dd>{q.youngestDriver}</dd><dt>Use</dt><dd>{q.businessUse ? 'Also for work' : 'Private'}</dd>
              <dt>At night</dt><dd>{q.parkedOnStreet ? 'On the street' : 'Off the street'}</dd><dt>Changes</dt><dd>{q.modified ? 'Modified' : 'None'}</dd>
            </> : <>
              {q.product === 'House' ? <><dt>Built</dt><dd>{q.yearBuilt}, {say(CONSTRUCTION, q.construction).toLowerCase()}</dd></> : <><dt>Alarm</dt><dd>{q.alarm ? 'Monitored' : 'None'}</dd></>}
              <dt>Use</dt><dd>{say(OCCUPANCY, q.occupancy)}</dd><dt>Flood</dt><dd>{say(FLOOD, q.floodRisk)}</dd>
            </>}
            <dt>Claims in five years</dt><dd>{q.declaredClaims} from the customer, {q.knownClaims} in our records</dd>
            <dt>Prepared by</dt><dd>{q.preparedBy}, {time(q.preparedAt)}</dd>
          </dl>
        </aside>
      </div>
    </main>
  );
}

function Decide({ q, act }: { q: Quote; act: (part: string, body: unknown) => Promise<void> }) {
  return (
    <section className="next">
      <h2>Should we insure this {PRODUCT[q.product].toLowerCase()}?</h2>
      <ul style={{ paddingLeft: '1.2rem', listStyle: 'disc' }}>{q.referralReasons.map(r => <li key={r}>{r}</li>)}</ul>
      <div className="row">
        <Reveal main label="Offer cover">{close => (
          <Form button="Offer cover" cancel={close} submit={f => {
            const extra = words(f, 'loading') || '0';
            if (!/^\d+(\.\d+)?$/.test(extra)) throw new Error('Enter the extra as a number, for example 10.');
            return act('/decide', { accept: true, reason: words(f, 'reason'), loading: Number(extra), excess: Number(words(f, 'excess')), conditions: words(f, 'conditions') });
          }}>
            <div className="pair"><Text name="loading" label="Extra on the price" hint="In percent, or leave empty" required={false} /><Choice name="excess" label="Excess" hint="You can raise it" options={q.excesses.map(x => [String(x), money(x)])} defaultValue={String(q.excess)} /></div>
            <Area name="conditions" label="Conditions for the customer" hint="Leave empty if there are none" required={false} /><Area name="reason" label="Reasons for your decision" />
          </Form>)}</Reveal>
        <Reveal label="Decline">{close => <Form button="Decline this quote" cancel={close} submit={f => act('/decide', { accept: false, reason: words(f, 'reason') })}><Area name="reason" label="Reasons" hint="Customer Service reads this to explain it to the customer." /></Form>}</Reveal>
      </div>
    </section>
  );
}
