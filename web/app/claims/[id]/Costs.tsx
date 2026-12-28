import { Area, amount, Form, Money, Reveal, Text, words } from '@/components/Form';
import { day, money, today, type Claim } from '@/lib/api';
import type { Act } from './Claims';

const FEE: Record<string, string> = { Waiting: 'Waiting for approval', Approved: 'Approved', Declined: 'Declined', Withdrawn: 'Withdrawn', Reversed: 'Reversed, no longer counted' };

/** What it costs to handle the claim. The settlement is shown beside it and never added in. */
export function CostSection({ claim, act }: { claim: Claim; act: Act }) {
  const { fees, handling, canRecord, approved, waiting } = claim.costs!;
  if (!handling && fees.length === 0 && !canRecord.allowed) return null;
  return (
    <section>
      <h2>Cost of handling</h2>
      {handling ? <>
        <div className="sums"><div><span>Staff time</span>{money(handling.staff)}</div><div><span>Supplier fees</span>{money(handling.fees)}</div><div><span>Handling cost</span><strong>{money(handling.total)}</strong></div></div>
        <p className="soft">{handling.paid > 0 ? `The customer was also paid ${money(handling.paid)}. That is the settlement, not a handling cost.` : 'The settlement is separate and is not included here.'}</p>
      </> : <p className="soft">{fees.length === 0 ? 'No supplier fees yet.' : `Approved supplier fees: ${money(approved)}.`} Fees are not part of the settlement.</p>}
      {waiting > 0 && <p>{money(waiting)} is waiting for approval and is not counted yet.</p>}
      {fees.map(f => (
        <div className="entry" key={f.id}>
          <p><strong>{f.supplier}</strong>, {money(f.amount)}. <span className={f.status === 'Waiting' ? 'warn' : 'soft'}>{FEE[f.status]}</span></p>
          <p>{f.description}</p>
          <p className="soft">Invoice {f.invoice}, {day(f.incurredOn)}. Recorded by {f.recordedBy}.{f.decidedBy && ` Last decision by ${f.decidedBy}.`}</p>
          {f.note && <p className="pre">{f.note}</p>}
          {(f.canDecide.allowed || f.canWithdraw.allowed || f.canReverse.allowed) && <div className="row" style={{ marginTop: '.6rem' }}>
            {f.canDecide.allowed && <>
              <Reveal main label="Approve fee">{close => <Form button="Approve" cancel={close} submit={x => act(`fees/${f.id}/decide`, { approve: true, reason: words(x, 'text') })}><Text name="text" label="What did you check?" /></Form>}</Reveal>
              <Reveal label="Decline fee">{close => <Form button="Decline" cancel={close} submit={x => act(`fees/${f.id}/decide`, { approve: false, reason: words(x, 'text') })}><Text name="text" label="Reason" /></Form>}</Reveal>
            </>}
            {f.canWithdraw.allowed && <Reveal quiet label="Withdraw">{close => <Form button="Withdraw" cancel={close} submit={x => act(`fees/${f.id}/withdraw`, { text: words(x, 'text') })}><Text name="text" label="Reason" /></Form>}</Reveal>}
            {f.canReverse.allowed && <Reveal quiet label="Reverse this fee">{close => <Form button="Reverse" cancel={close} submit={x => act(`fees/${f.id}/reverse`, { text: words(x, 'text') })}><Text name="text" label="Reason" /></Form>}</Reveal>}
          </div>}
        </div>))}
      {canRecord.allowed && <Reveal label="Add a supplier fee">{close => (
        <Form button="Send for approval" cancel={close} submit={(f, requestId) => act('fees', { requestId, supplier: words(f, 'supplier'), invoice: words(f, 'invoice'), description: words(f, 'description'), amount: amount(f, 'amount'), incurredOn: words(f, 'date') })}>
          <Text name="supplier" label="Supplier" /><Text name="invoice" label="Invoice number" /><Money name="amount" label="Amount" /><Text name="date" type="date" label="Date of the work" min={claim.receivedOn} max={today()} /><Area name="description" label="What is it for?" />
        </Form>)}</Reveal>}
    </section>
  );
}
