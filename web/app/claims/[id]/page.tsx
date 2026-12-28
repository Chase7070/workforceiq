'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useCallback, useEffect, useState } from 'react';
import ClaimHelp from '@/components/ClaimHelp';
import Shell, { useMe } from '@/components/Shell';
import { ApiError, day, get, lastDay, money, post, STATUS, time, type Claim } from '@/lib/api';
import { CloseClaim, Evidence, Holds, Proposals, ProposeForm, Reassign, Reviews, type Act } from './Claims';
import { CostSection } from './Costs';
import { Payments } from './Payments';

export default function Page() { return <Shell><ClaimPage /></Shell>; }

function ClaimPage() {
  const me = useMe();
  const { id } = useParams<{ id: string }>();
  const [claim, setClaim] = useState<Claim | null>(null);
  const [problem, setProblem] = useState('');
  const load = useCallback(async () => {
    try { setClaim(await get<Claim>(`/claims/${encodeURIComponent(id)}`)); setProblem(''); }
    catch (e) { setProblem((e as ApiError).status === 404 ? 'This claim does not exist, or your job does not give you access to it.' : (e as Error).message); setClaim(null); }
  }, [id]);
  useEffect(() => { load(); }, [load]);

  /** Sends one change, then shows the claim as it is now. After a conflict the page also reloads, so nobody acts on an old view. */
  const act: Act = async (path, body) => {
    try { await post(`/claims/${id}/${path}`, body); }
    catch (e) { if ((e as ApiError).status === 409) load(); throw e; }
    await load();
  };

  if (problem) return <main><h1>Claim not available</h1><p className="warn">{problem}</p></main>;
  if (!claim) return <main><p className="soft">Loading</p></main>;
  const { customer, policy, report, can } = claim;
  const open = claim.tasks.filter(t => t.status === 'Open');

  return (
    <main>
      <p className="soft">{claim.reference}</p>
      <h1>{policy.insuredItem}</h1>
      <p style={{ marginTop: '.5rem', fontSize: '1.15rem' }}>{STATUS[claim.status]}{claim.onHold && <span className="warn">. On hold for an independent review</span>}</p>

      <div className="claim">
        <div>
          {can.propose.allowed && <section className="next"><h2>Propose an outcome</h2><p>The evidence is complete. Propose a settlement or a decline, and the right person will be asked to decide.</p><ProposeForm act={act} /></section>}
          {can.close.allowed && <CloseClaim claim={claim} act={act} />}
          {claim.payments && (claim.approval || claim.payments.length > 0) && <Payments claim={claim} act={act} />}
          {claim.proposals && <Proposals claim={claim} act={act} />}
          {claim.onHold && claim.holds && <Holds claim={claim} act={act} />}
          {claim.reviews && <Reviews claim={claim} act={act} />}
          {claim.evidence && <Evidence claim={claim} act={act} />}
          {report && <section>
            <h2>What was reported</h2>
            <p className="pre">{report.whatHappened}</p>
            <dl className="facts">
              <dt>Affected</dt><dd>{report.affectedAreas}</dd><dt>Cause</dt><dd>{report.cause}</dd>
              {report.immediateHelp && <><dt>Urgent help</dt><dd>{report.immediateHelp}</dd></>}
            </dl>
          </section>}
          {claim.costs && <CostSection claim={claim} act={act} />}
          {!claim.onHold && claim.holds && <Holds claim={claim} act={act} />}
          <section>
            <h2>History</h2>
            <ol className="history">{claim.history.map(h => <li key={h.id}><strong>{h.action}</strong> <span className="when">{time(h.at)}{h.who && `, ${h.who}`}</span>{h.detail && <p className="pre">{h.detail}</p>}</li>)}</ol>
          </section>
        </div>

        <aside>
          {open.length > 0 && <section>
            <h2>Next</h2>
            <ul>{open.map(t => (
              <li key={t.id} style={{ marginBottom: '1.1rem' }}>
                <p><strong>{t.mine ? 'You' : t.assignee?.name ?? 'Nobody available'}</strong>{!t.mine && t.assignee && <span className="soft">, {t.assignee.position}</span>}</p>
                <p>{t.title}</p><p className="soft">{t.doneWhen}</p>
                <p className={t.late ? 'warn' : 'soft'}>{t.late ? 'Was due' : 'Due'} {time(t.dueAt)}</p>
                {t.options && <Reassign task={t} done={load} />}
              </li>))}</ul>
          </section>}
          <section style={open.length ? undefined : { marginTop: 0 }}>
            <h2>About this claim</h2>
            <dl className="facts" style={{ marginTop: 0 }}>
              <dt>Customer</dt><dd>{customer.name}{customer.email && <><br />{customer.email}</>}{report && <><br />Prefers {report.contactChannel.toLowerCase()}</>}</dd>
              <dt>Claims contact</dt><dd>{claim.officer.name}</dd>
              <dt>Date of loss</dt><dd>{day(claim.lossDate)}</dd>
              <dt>Received</dt><dd>{day(claim.receivedOn)}</dd>
              {claim.followUpOn && <><dt>Follow up</dt><dd>{day(claim.followUpOn)}</dd></>}
              <dt>Policy</dt><dd>{me.seesCustomers ? <Link href={`/policies/${policy.id}`}>{policy.number}</Link> : policy.number}<br />{day(policy.startsOn)} to {lastDay(policy.endsOn)}</dd>
              {policy.sumInsured != null && <><dt>Sum insured</dt><dd>{money(policy.sumInsured)}</dd><dt>Excess</dt><dd>{money(policy.excess!)}</dd>{policy.conditions && <><dt>Conditions</dt><dd className="pre">{policy.conditions}</dd></>}</>}
            </dl>
          </section>
          <ClaimHelp claim={claim.id} changed={claim} />
        </aside>
      </div>
    </main>
  );
}
