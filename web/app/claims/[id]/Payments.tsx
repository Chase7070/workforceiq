'use client';

import { amount, Area, Check, Choice, Form, Money, Reveal, words } from '@/components/Form';
import { useMe } from '@/components/Shell';
import { money, time, type Claim, type Payment } from '@/lib/api';
import type { Act } from './Claims';

const STATE: Record<string, string> = {
  PendingReview: 'Waiting for an independent check', OnHold: 'On hold', Released: 'Released, waiting for the result', Unknown: 'Result unknown', Paid: 'Paid', Failed: 'Failed', Cancelled: 'Cancelled before release',
};

export function Payments({ claim, act }: { claim: Claim; act: Act }) {
  const me = useMe();
  const finance = me.position.includes('Finance');
  const approval = claim.approval;
  const failed = claim.payments!.find(p => p.needsReplacement);
  return (
    <section>
      <h2>Payment</h2>
      {approval ? <>
      <div className="sums">
        <div><span>Approved, {approval.reference}</span><strong className="amount">{money(approval.amount)}</strong></div>
        <div><span>Paid</span><strong className="amount">{money(approval.paid)}</strong></div>
        <div><span>In progress</span><strong className="amount">{money(approval.committed)}</strong></div>
        <div><span>{approval.available < 0 ? 'Over the approved total' : 'Still to arrange'}</span><strong className={'amount' + (approval.available < 0 ? ' warn' : '')}>{money(Math.abs(approval.available))}</strong></div>
      </div>
      <p className="soft" style={{ marginTop: '.7rem' }}>Payee {approval.payeeReference}. Payments here are simulated.</p>
      </> : <p><strong>No payment can move.</strong> The approval was withdrawn and Claims has to make a new decision. A payment that was already released can still get its result.</p>}

      {claim.can.preparePayment.allowed && approval && approval.available > 0 && <div className="next" style={{ marginTop: '1.2rem' }}>
        <h3>{failed ? `Replace ${failed.reference}` : 'Prepare a payment'}</h3>
        <p>Match the approval, amount and payee first. Someone else must release it.</p>
        <Form key={claim.payments!.length} button="Prepare payment" submit={(f, requestId) => act('payments', { requestId, amount: amount(f, 'amount'), payeeDetailsChanged: f.has('changed'), replacesId: failed?.id ?? null, causeResolved: failed ? words(f, 'cause') : null })}>
          <Money name="amount" label="Amount" defaultValue={(failed ? Math.min(failed.amount, approval.available) : approval.available).toFixed(2)} />
          {failed && <Area name="cause" label="How was the cause of the failure resolved?" />}
          <Check name="changed" label="The payment details have changed since approval" />
        </Form>
      </div>}

      <div style={{ marginTop: '1.4rem' }}>{claim.payments!.map(p => <Item key={p.id} p={p} finance={finance} hasApproval={approval != null} act={act} />)}</div>

      {claim.can.reconcile.allowed && <div className="next">
        <h3>Reconcile</h3><p>Everything is paid. Compare the results with the approved total, then hand the claim back to Claims.</p>
        <Form button="Confirm it matches" submit={f => act('reconcile', { text: words(f, 'text') })}><Area name="text" label="What did you compare?" /></Form>
      </div>}
      {finance && approval && approval.available < 0 && <p className="warn">Payments are above the approved total. Finance and Claims must resolve this together. Nothing is recovered automatically.</p>}
      {claim.can.declareInterest.allowed && <p style={{ marginTop: '1.2rem' }}><button type="button" className="link" onClick={() => { if (confirm('Step back from this claim? You cannot undo this, and you will not be able to handle its payments.')) act('declare-interest', {}).catch(e => alert(e.message)); }}>I have a personal interest in this claim</button></p>}
    </section>
  );
}

function Item({ p, finance, hasApproval, act }: { p: Payment; finance: boolean; hasApproval: boolean; act: Act }) {
  const path = `payments/${p.id}/`;
  return (
    <div className={p.canRelease.allowed ? 'next' : 'entry'}>
      <p><strong>{p.reference}</strong> <span className={['OnHold', 'Unknown', 'Failed'].includes(p.status) ? 'warn' : 'soft'}>{p.status === 'OnHold' && p.escalated ? 'With the Head of Finance' : STATE[p.status]}</span></p>
      <p className="amount">{money(p.amount)}</p>
      <p className="soft small">Prepared by {p.preparedBy.name}, {time(p.preparedAt)}.{p.releasedBy && ` Released by ${p.releasedBy.name}, ${time(p.releasedAt!)}.`}{p.delegationReference && ` Delegation ${p.delegationReference}.`}{p.replaces && ` Replaces ${p.replaces}.`}</p>
      {p.holdReason && <p>{p.holdReason}</p>}
      {p.escalationReason && <p className="pre">{p.escalated ? 'Sent to the Head of Finance' : 'The Head of Finance must decide after a manager checks this'}: {p.escalationReason}</p>}
      {p.payeeDetailsChanged && <p className={p.verified ? 'soft' : 'warn'}>{p.verified ? 'Changed payment details were confirmed independently.' : 'Changed payment details are not confirmed yet.'}</p>}
      {p.releaseReason && <p className="pre soft">Release check: {p.releaseReason}</p>}
      {p.resultNote && <p className="pre soft">{p.resultNote}</p>}
      {p.status === 'Unknown' && <p>Do not send it again. The first payment could still arrive.</p>}
      {finance && !p.canRelease.allowed && (p.status === 'PendingReview' || p.status === 'OnHold' && p.escalated && !p.needsResolving) && <p>You cannot release this. {p.canRelease.why}</p>}
      {finance && hasApproval && p.needsResolving && !p.canResolve.allowed && p.canResolve.why !== p.holdReason && <p>You cannot resolve this hold. {p.canResolve.why}</p>}
      <div className="row">
        {p.canRelease.allowed && <Reveal main label="Release payment">{close => <Form button={`Release ${money(p.amount)}`} cancel={close} submit={f => act(path + 'release', { text: words(f, 'text') })}><Area name="text" label="What did you check?" hint="The approval, payee, remaining amount, your delegation and your independence." /></Form>}</Reveal>}
        {p.canEscalate.allowed && <Reveal label="Send to the Head of Finance">{close => <Form button="Send" cancel={close} submit={f => act(path + 'escalate', { text: words(f, 'text') })}><Area name="text" label="Why?" hint="What you checked, and why it needs them. For example a total above the limit, an unusual payee or pressure to skip a check." /></Form>}</Reveal>}
        {p.canResolve.allowed && <Reveal label="Resolve the hold">{close => <Form button="Resolve" cancel={close} submit={f => act(path + 'resolve', { text: words(f, 'text') })}><Area name="text" label={p.payeeDetailsChanged && !p.verified ? 'Reference of the independent check' : 'What did you check against the new approval?'} hint={p.payeeDetailsChanged && !p.verified ? 'Use a contact you already had, never one from the change request.' : undefined} /></Form>}</Reveal>}
        {p.canRecordResult.allowed && <Reveal main label="Record the result">{close => <Form button="Save result" cancel={close} submit={f => act(path + 'result', { status: words(f, 'status'), note: words(f, 'note') })}>
          <Choice name="status" label="Simulated result" options={([['Paid', 'Paid'], ['Failed', 'Failed'], ['Unknown', 'Not known yet']] as [string, string][]).filter(([k]) => k !== p.status)} /><Area name="note" label="What confirms this?" /></Form>}</Reveal>}
        {p.canCancel.allowed && <Reveal label="Cancel payment">{close => <Form button="Cancel this payment" cancel={close} submit={f => act(path + 'cancel', { text: words(f, 'text') })}><Area name="text" label="Reason" /></Form>}</Reveal>}
      </div>
    </div>
  );
}
