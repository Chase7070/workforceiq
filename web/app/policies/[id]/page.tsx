'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { Form, Reveal, Text, words } from '@/components/Form';
import Identity from '@/components/Identity';
import Shell, { useMe } from '@/components/Shell';
import { useRecord } from '@/components/useRecord';
import { day, lastDay, money, period, today, type Policy } from '@/lib/api';

export default function Page() { return <Shell><PolicyPage /></Shell>; }

function PolicyPage() {
  const me = useMe();
  const { id } = useParams<{ id: string }>();
  const { record: p, problem, act } = useRecord<Policy>(`/policies/${encodeURIComponent(id)}`, 'This policy does not exist, or your job does not give you access.');
  if (problem) return <main><h1>Policy not available</h1><p className="warn">{problem}</p></main>;
  if (!p) return <main><p className="soft">Loading</p></main>;
  const quote = `/customers/${p.customer.id}/quote?policy=${p.id}`;
  const service = me.position === 'CustomerServiceOfficer';

  return (
    <main>
      <p className="soft">{p.number}</p>
      <h1>{p.insuredItem}</h1>
      <p style={{ marginTop: '.5rem', fontSize: '1.15rem' }}>{p.state === 'Active' ? `Covered until ${lastDay(p.endsOn)}` : p.state === 'Upcoming' ? `Cover starts on ${day(p.startsOn)}` : p.state === 'Cancelled' ? p.endsOn <= p.startsOn ? 'Cancelled before cover started' : `Cancelled. ${p.endsOn > today() ? 'Cover ends' : 'Cover ended'} on ${day(p.endsOn)}` : `Cover ended after ${lastDay(p.endsOn)}`}</p>

      <div className="claim">
        <div>
          {p.renewedAs && <section className="next"><h2>Already renewed</h2><p><Link href={`/policies/${p.renewedAs.id}`}>Open {p.renewedAs.number}</Link></p></section>}
          {p.canRenew.allowed && <section className="next"><h2>Time to renew</h2><p>{p.state === 'Ended' ? 'Cover stopped yesterday. Today is the last day to renew without a gap.' : `Cover stops after ${lastDay(p.endsOn)} unless the customer agrees to another year.`}</p><p><Link href={`${quote}&kind=Renewal`} className="main-button">Prepare the renewal</Link></p></section>}
          {p.state === 'Cancelled' && <section className="next"><h2>Why it was cancelled</h2><p className="pre">{p.cancelReason}</p>{p.refund != null && <p>The unused part of the price is {money(p.refund)}. No money is sent in this demo.</p>}</section>}
          <section>
            <h2>Cover</h2>
            <div>{p.versions.map(v => (
              <div className="entry" key={v.number}>
                <p><strong>From {day(v.from)}</strong>{v.number === p.now.number && p.state === 'Active' && <span className="soft">, applies now</span>}</p>
                <div className="sums"><div><span>Sum insured</span>{money(v.sumInsured)}</div><div><span>Excess</span>{money(v.excess)}</div><div><span>Price a year</span>{money(v.premium)}</div></div>
                {v.conditions && <p className="pre">{v.conditions}</p>}
                {v.quoteId && me.seesQuotes && <p><Link href={`/quotes/${v.quoteId}`}>See the quote</Link></p>}
              </div>))}</div>
          </section>
          {service && (p.canChange.allowed || p.canCancel.allowed) && <section>
            <h2>Changes</h2>
            {!p.canRenew.allowed && !p.renewedAs && <p className="soft" style={{ marginBottom: '.9rem' }}>{p.canRenew.why}</p>}
            <div className="row">
              <Link href={`${quote}&kind=Change`} className="plain-button">Change the cover</Link>
              <Reveal label="Cancel the policy">{close => (
                <Form button="Cancel this policy" cancel={close} submit={f => act('/cancel', { from: words(f, 'from'), reason: words(f, 'reason'), identityChecked: f.has('identity') })}>
                  <Text name="from" type="date" label="First day without cover" min={today()} hint="Losses before this day can still be claimed." /><Text name="reason" label="Why does the customer want to cancel?" /><Identity />
                </Form>)}</Reveal>
            </div>
          </section>}
        </div>
        <aside>
          <h2>About this policy</h2>
          <dl className="facts"><dt>Customer</dt><dd><Link href={`/customers/${p.customer.id}`}>{p.customer.name}</Link></dd><dt>Period</dt><dd>{period(p)}</dd></dl>
        </aside>
      </div>
    </main>
  );
}
