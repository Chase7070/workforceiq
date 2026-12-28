'use client';

import { useState } from 'react';
import { amount, Area, Check, Choice, Form, Money, Reveal, Text, words } from '@/components/Form';
import { useMe } from '@/components/Shell';
import Suggest from '@/components/Suggest';
import { money, post, REASON, time, today, type Claim, type ClaimTask, type Proposal } from '@/lib/api';

export type Act = (path: string, body: unknown) => Promise<void>;
type Props = { claim: Claim; act: Act };

export function Reassign({ task, done }: { task: ClaimTask; done: () => Promise<void> }) {
  const [open, setOpen] = useState(false);
  if (!open) return <button type="button" className="link" onClick={() => setOpen(true)}>Give to someone else</button>;
  return (
    <Form button="Reassign" cancel={() => setOpen(false)} submit={async f => { await post(`/tasks/${task.id}/reassign`, { employeeId: Number(f.get('to')), reason: words(f, 'reason'), forIndependence: f.has('independence') }); await done(); }}>
      <Suggest from={task.options!} label="Who takes it?" />
      <Text name="reason" label="Reason" hint="Only managers in your department can read this." />
      {task.assignee && <Check name="independence" label={`${task.assignee.name} may not be independent. Keep them off this claim for good.`} />}
    </Form>
  );
}

// ---------- evidence ----------

export function Evidence({ claim, act }: Props) {
  const can = claim.can.handleEvidence.allowed;
  const missing = claim.evidence!.some(e => e.status === 'Outstanding');
  return (
    <section>
      <h2>Evidence</h2>
      <div>
        {claim.evidence!.map(e => (
          <div className="entry" key={e.id}>
            <p><strong>{e.name}</strong> <span className={e.status === 'Outstanding' ? 'warn' : 'soft'}>{e.status === 'Outstanding' ? 'Still needed' : e.status === 'Received' ? 'Received' : 'Alternative accepted'}</span></p>
            <p className="soft">{e.note || e.whyNeeded}</p>
            {can && e.status === 'Outstanding' && <div className="row">
              <Reveal label="Mark as received">{close => <Form button="Save" cancel={close} submit={f => act(`evidence/${e.id}`, { status: 'Received', note: words(f, 'note') })}><Text name="note" label="What was received?" hint="For example the date and file name. This demo does not store files." /></Form>}</Reveal>
              {!e.needsManagerForAlternative && <Reveal label="Accept an alternative">{close => <Form button="Save" cancel={close} submit={f => act(`evidence/${e.id}`, { status: 'AlternativeAccepted', note: words(f, 'note') })}><Area name="note" label="What do you accept instead, and why is it good enough?" /></Form>}</Reveal>}
            </div>}
            {can && e.status === 'Outstanding' && e.needsManagerForAlternative && <p className="soft small">If the customer cannot provide this, a Claims Manager can accept an alternative.</p>}
          </div>
        ))}
      </div>
      {can && <Reveal label={missing ? 'Ask the customer for what is missing' : 'Ask for something else'}>{close => (
        <Form button="Record the request" cancel={close} submit={f => act('evidence-request', { followUpOn: words(f, 'followUpOn'), newItems: words(f, 'name') ? [{ name: words(f, 'name'), whyNeeded: words(f, 'why') }] : [] })}>
          <p className="soft">{missing ? 'Everything still needed goes on one list. You can add one more item.' : 'Add the item you need.'}</p>
          <Text name="name" label="Extra item" required={!missing} /><Text name="why" label="Why is it needed?" required={!missing} />
          <Text name="followUpOn" type="date" label="Follow up on" min={today()} />
        </Form>)}</Reveal>}
    </section>
  );
}

// ---------- proposal and decision ----------

export function ProposeForm({ act, path = 'proposals', revise, current }: { act: Act; path?: string; revise?: boolean; current?: Proposal }) {
  const [kind, setKind] = useState('Settlement');
  const [known, setKnown] = useState(true);
  const settlement = kind === 'Settlement';
  return (
    <Form button={revise ? 'Send for a new decision' : 'Send for a decision'} submit={f => {
      const total = settlement || known ? amount(f, 'amount') : null;
      return act(path, { kind, amount: total, repairEstimate: amount(f, 'estimate'), mayExceedTopBand: f.has('mayExceed'), reasons: words(f, 'reasons'), payeeReference: words(f, 'payee') });
    }}>
      {!revise && <fieldset><legend>Outcome</legend>
        <label className="check"><input type="radio" name="kind" checked={settlement} onChange={() => setKind('Settlement')} />Pay a settlement</label>
        <label className="check"><input type="radio" name="kind" checked={!settlement} onChange={() => setKind('Decline')} />Decline the claim</label>
      </fieldset>}
      {settlement ? <>
        <Money name="amount" label={revise ? 'Full revised settlement' : 'Full proposed settlement'} hint="The whole amount for this claim in New Zealand dollars, not one instalment and not only the increase." defaultValue={current?.amount?.toFixed(2)} />
        <Money name="estimate" label="Repair estimate" hint="From the contractor. It is kept separate from the settlement." required={false} defaultValue={current?.repairEstimate?.toFixed(2)} />
        <Text name="payee" label="Payee reference" hint="A reference from the approved payee record. Do not enter bank details." defaultValue={current?.payeeReference} />
      </> : <>
        <p className="soft">A decline is decided by what would be payable if your reason for declining did not apply. Do not enter zero just because nothing will be paid.</p>
        <label className="check"><input type="checkbox" checked={!known} onChange={e => setKnown(!e.target.checked)} />This cannot be estimated yet</label>
        {known ? <Money name="amount" label="Potential settlement" /> : <Check name="mayExceed" label={`The evidence suggests it may be more than ${money(100000)}`} />}
      </>}
      <Area name="reasons" label="Reasons" />
    </Form>
  );
}

const PROPOSAL: Record<string, string> = { NeedsAssessment: 'Needs an assessment', Pending: 'Waiting for a decision', Returned: 'Returned', Superseded: 'No longer in force' };

export function Proposals({ claim, act }: Props) {
  if (claim.proposals!.length === 0) return null;
  return (
    <section>
      <h2>Proposals and decisions</h2>
      <div>
        {claim.proposals!.map(p => {
          const settlement = p.kind === 'Settlement';
          return (
            <div className={p.canDecide?.allowed ? 'next' : 'entry'} key={p.id}>
              <p><strong>{settlement ? 'Settlement' : 'Decline'}</strong> <span className="soft">{p.reference}. {p.status === 'Approved' ? (settlement ? 'Approved' : 'Decline confirmed') : PROPOSAL[p.status]}</span></p>
              <p className="amount">{p.amount == null ? 'Not assessed yet' : money(p.amount)}</p>
              {!settlement && <p className="soft">What would be payable without the reason for declining. Nothing is paid on a decline.</p>}
              <p className="pre">{p.reasons}</p>
              <p className="soft">{p.repairEstimate != null && `Repair estimate ${money(p.repairEstimate)}. `}{settlement && `Payee ${p.payeeReference}. `}Needs at least the {p.minimumLevel} level.{p.replaces && ` Follows ${p.replaces}.`}</p>
              <p className="soft small">Proposed by {p.preparedBy.name}, {time(p.preparedAt)}</p>
              {p.assessmentNote && <p className="pre">Assessment: {p.assessmentNote}</p>}
              {p.decisionReason && <p className="pre">{p.decidedBy ? `${p.decidedBy.name}, ${time(p.decidedAt!)}: ` : 'Returned: '}{p.decisionReason}{p.delegationReference && <span className="soft"> Delegation {p.delegationReference}.</span>}</p>}
              {p.canDecide && !p.canDecide.allowed && <p>You cannot decide this. {p.canDecide.why}</p>}
              {p.canDecide?.allowed && <div className="row">
                {p.status === 'NeedsAssessment'
                  ? <Reveal main label="Record the potential settlement">{close => <Form button="Save assessment" cancel={close} submit={f => act(`proposals/${p.id}/assess`, { amount: amount(f, 'amount'), note: words(f, 'note') })}><Money name="amount" label="Potential settlement" /><Area name="note" label="How did you assess it?" /></Form>}</Reveal>
                  : <Reveal main label={settlement ? 'Approve settlement' : 'Decline claim'}>{close => <Form button={settlement ? `Approve ${money(p.amount!)}` : 'Decline claim'} cancel={close} submit={f => act(`proposals/${p.id}/decide`, { text: words(f, 'text') })}><p>Being within your limit is not enough. Check the evidence, the cover and your own independence first.</p><Area name="text" label="Reasons for your decision" /></Form>}</Reveal>}
                <Reveal label="Send back">{close => <Form button="Send back" cancel={close} submit={f => act(`proposals/${p.id}/return`, { text: words(f, 'text') })}><Area name="text" label="What needs to change?" /></Form>}</Reveal>
              </div>}
            </div>
          );
        })}
      </div>
      {claim.can.revise.allowed && <Reveal label="Revise the settlement">{close => <Revise claim={claim} act={act} close={close} />}</Reveal>}
    </section>
  );
}

function Revise({ claim, act, close }: Props & { close: () => void }) {
  return <><p style={{ marginBottom: '1rem' }}>Payment stops at once. The new total needs its own decision, even if it is lower. <button type="button" className="link" onClick={close}>Keep the current settlement</button></p>
    <ProposeForm act={act} path="revise" revise current={claim.proposals!.find(p => p.reference === claim.approval?.reference)} /></>;
}

// ---------- independent review ----------

export function Holds({ claim, act }: Props) {
  const me = useMe();
  const raise = claim.can.raiseHold.allowed;
  const [reason, setReason] = useState('');
  if (claim.holds!.length === 0 && !raise) return null;
  return (
    <section>
      <h2>Independent review</h2>
      <div>
        {claim.holds!.length === 0 && <p className="soft">No concerns recorded.</p>}
        {claim.holds!.map(h => (
          <div className={h.canClear.allowed ? 'next' : 'entry'} key={h.id}>
            <p><strong>{h.clearedAt ? `Cleared ${time(h.clearedAt)}` : 'On hold'}</strong> <span className="soft">Raised {time(h.raisedAt)}. {h.reviewer ? `Reviewer: ${h.reviewer.name}, ${h.reviewer.position}.` : 'No independent reviewer is available. Risk and Compliance needs to help find one.'}</span></p>
            {h.reason && <p>{REASON[h.reason]}{h.conflictedPerson && `: ${h.conflictedPerson}`}</p>}
            {h.details && <p className="pre">{h.details}</p>}
            {h.findings && <p className="pre">Findings: {h.findings}</p>}
            {h.restricted && <p className="soft small">The full details are only open to the reviewer and senior Claims staff.</p>}
            {h.canClear.allowed && <Reveal main label="Clear this hold">{close => (
              <Form button="Clear hold" cancel={close} submit={f => act(`holds/${h.id}/clear`, { findings: words(f, 'findings'), conflictConfirmed: h.isConflict ? f.get('conflict') === 'yes' : null })}>
                <p>Only clear it if the concern is fully resolved. If it is not, leave it on hold. Clearing does not approve the claim.</p>
                {h.isConflict && <Choice name="conflict" label="Is there a conflict?" options={[['yes', 'Yes, this person stays off the claim for good'], ['no', 'No, and my findings explain why']]} />}
                <Area name="findings" label="Findings and evidence" />
              </Form>)}</Reveal>}
          </div>
        ))}
      </div>
      {raise && <Reveal label="Raise a concern">{close => (
        <Form button="Put on hold" cancel={close} submit={async f => { await act('holds', { reason, details: words(f, 'details'), conflictedEmployeeId: f.get('person') ? Number(f.get('person')) : null }); close(); }}>
          <p>Every decision and payment on this claim stops until an independent person has looked at it.</p>
          <div><label htmlFor="hold-reason">Concern</label><select id="hold-reason" required value={reason} onChange={e => setReason(e.target.value)}><option value="" disabled>Choose one</option>{Object.entries(REASON).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></div>
          {reason === 'ConflictOfInterest' && <Choice name="person" label="Whose independence is in question?" options={claim.claimsPeople.map(p => [String(p.id), p.id === me.id ? `Me, ${p.name}` : `${p.name}, ${p.position}`])} />}
          <Area name="details" label="What did you observe?" hint="Facts only, no accusations. Only the reviewer, senior Claims staff and you can read this." />
        </Form>)}</Reveal>}
    </section>
  );
}

// ---------- customer review and closing ----------

export function Reviews({ claim, act }: Props) {
  if (claim.reviews!.length === 0 && !claim.can.requestReview.allowed) return null;
  return (
    <section>
      <h2>Customer&apos;s request for a review</h2>
      <div>
        {claim.reviews!.map(r => (
          <div className={r.canComplete.allowed ? 'next' : 'entry'} key={r.id}>
            <p><strong>{r.outcome === 'Upheld' ? 'Decline confirmed' : r.outcome === 'Reopened' ? 'Claim reopened' : r.reviewer ? 'Being reviewed' : 'Waiting for a reviewer'}</strong> <span className="soft">{r.reviewer ? `Reviewer: ${r.reviewer.name}` : 'No independent reviewer is available yet'}</span></p>
            <p className="pre">{r.grounds}</p>
            {r.reasons && <p className="pre">Outcome: {r.reasons}</p>}
            {r.canComplete.allowed && <Form button="Record outcome" submit={f => act(`reviews/${r.id}/complete`, { outcome: words(f, 'outcome'), reasons: words(f, 'reasons') })}>
              <Choice name="outcome" label="Outcome" options={[['Upheld', 'Confirm the decline'], ['Reopened', 'Reopen the claim for a new proposal and decision']]} /><Area name="reasons" label="Reasons" />
            </Form>}
          </div>
        ))}
      </div>
      {claim.can.requestReview.allowed && <Reveal label="Record a review request">{close => <Form button="Save request" cancel={close} submit={f => act('reviews', { text: words(f, 'text') })}><Area name="text" label="Why does the customer disagree?" hint="Someone who did not make the decision will look at it." /></Form>}</Reveal>}
    </section>
  );
}

export function CloseClaim({ claim, act }: Props) {
  const declined = claim.status === 'Declined';
  return (
    <section className="next">
      <h2>Tell the customer and close</h2>
      <p>{declined ? 'Explain the decision and how to ask for an independent review.' : 'The settlement is fully paid and reconciled.'} This demo does not send messages, so record what was sent.</p>
      <Form button="Record and close claim" submit={f => act('close', { text: words(f, 'text') })}><Area name="text" label="How and when was the customer told?" /></Form>
    </section>
  );
}
