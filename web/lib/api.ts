export class ApiError extends Error {
  constructor(public status: number, message: string) { super(message); }
}

async function call<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch('/api/v1' + path, { ...init, cache: 'no-store', headers: { 'Content-Type': 'application/json', 'X-WorkforceIQ': '1' } });
  } catch {
    throw new ApiError(0, 'WorkforceIQ cannot be reached. What you typed is still here, so you can try again.');
  }
  const text = await response.text();
  let body: unknown = null;
  try { body = text ? JSON.parse(text) : null; } catch { /* handled below */ }
  if (!response.ok) {
    const message = (body as { error?: string } | null)?.error ?? 'WorkforceIQ cannot be reached. What you typed is still here, so you can try again.';
    if (response.status === 401 && !path.startsWith('/auth/') && path !== '/me') location.assign('/login');
    throw new ApiError(response.status, message);
  }
  return body as T;
}

export const get = <T,>(path: string) => call<T>(path);
export const post = <T = null,>(path: string, body: unknown = {}) => call<T>(path, { method: 'POST', body: JSON.stringify(body) });

export const money = (n: number) => (n < 0 ? '-' : '') + 'NZ$' + Math.abs(n).toLocaleString('en-NZ', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
export const day = (iso: string) => new Date(iso + 'T12:00:00Z').toLocaleDateString('en-NZ', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
export const time = (iso: string) => new Date(iso).toLocaleString('en-NZ', { day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', timeZone: 'Pacific/Auckland' });
export const today = () => new Date().toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' });

export type Me = { id: number; name: string; position: string; title: string; department: string; seesClaims: boolean; seesCustomers: boolean; seesQuotes: boolean; seesCosts: boolean; seesLedger: boolean; seesReports: boolean };
export type Person = { id: number; name: string; position: string };
export type Can = { allowed: boolean; why: string | null };

export type TaskRow = { id: number; title: string; doneWhen: string; dueAt: string; late: boolean; claimId: number; claim: string; customer: string; address: string; assignee: string | null };
export type ClaimRow = { id: number; reference: string; customer: string; address: string; status: string; onHold: boolean; officer: string; receivedOn: string };

export type Evidence = { id: number; name: string; whyNeeded: string; status: string; note: string; needsManagerForAlternative: boolean };
export type Hold = { id: number; raisedAt: string; clearedAt: string | null; reviewer: Person | null; restricted: boolean; reason: string | null; details: string; conflictedPerson: string | null; isConflict: boolean; findings: string; canClear: Can };
export type Proposal = { id: number; reference: string; kind: 'Settlement' | 'Decline'; amount: number | null; repairEstimate: number | null; mayExceedTopBand: boolean; reasons: string; assessmentNote: string; payeeReference: string; minimumLevel: string; status: string; preparedBy: Person; preparedAt: string; decidedBy: Person | null; decidedAt: string | null; decisionReason: string; delegationReference: string; replaces: string | null; canDecide: Can | null };
export type Payment = { id: number; reference: string; amount: number; payeeReference: string; status: string; holdReason: string; escalated: boolean; escalationReason: string; payeeDetailsChanged: boolean; verified: boolean; preparedBy: Person; preparedAt: string; releasedBy: Person | null; releasedAt: string | null; releaseReason: string; delegationReference: string; resultNote: string; replaces: string | null; needsReplacement: boolean; needsResolving: boolean; canRelease: Can; canEscalate: Can; canResolve: Can; canCancel: Can; canRecordResult: Can };
export type Review = { id: number; grounds: string; recordedAt: string; reviewer: Person | null; outcome: string | null; reasons: string; completedAt: string | null; canComplete: Can };
export type ClaimTask = { id: number; title: string; doneWhen: string; status: string; dueAt: string; late: boolean; assignee: Person | null; mine: boolean; chosen: boolean; options: Suggestions | null };
export type Suggestions = { people: { id: number; name: string; position: string; why: string }[]; away: string[] };
export type Claim = {
  costs: ClaimCosts | null;
  id: number; reference: string; status: string; onHold: boolean; receivedOn: string; lossDate: string; officer: Person; followUpOn: string | null; closedAt: string | null;
  customer: { name: string; email: string; phone: string };
  policy: { id: number; number: string; product: Product; insuredItem: string; startsOn: string; endsOn: string; sumInsured: number | null; excess: number | null; conditions: string };
  report: { whatHappened: string; affectedAreas: string; cause: string; waterDamage: boolean; contactChannel: string; immediateHelp: string } | null;
  evidence: Evidence[] | null; holds: Hold[] | null; proposals: Proposal[] | null;
  approval: { reference: string; amount: number; payeeReference: string; decidedBy: Person; decidedAt: string; available: number; paid: number; committed: number } | null;
  payments: Payment[] | null; reviews: Review[] | null; tasks: ClaimTask[]; claimsPeople: Person[];
  can: Record<'handleEvidence' | 'propose' | 'raiseHold' | 'revise' | 'requestReview' | 'close' | 'preparePayment' | 'reconcile' | 'declareInterest', Can>;
  history: { id: number; at: string; who: string | null; action: string; detail: string }[];
};

export const STATUS: Record<string, string> = {
  Review: 'Under review', AwaitingEvidence: 'Waiting for evidence', AwaitingDecision: 'Waiting for a decision', Approved: 'Approved, with Finance',
  Declined: 'Declined', Reconciled: 'Paid, customer to be told', Closed: 'Closed',
};
export const REASON: Record<string, string> = {
  ConflictOfInterest: 'Conflict of interest', DisputedCoverage: 'Cover is disputed or unclear', DisputedCause: 'Cause of the loss is disputed',
  SuspectedIrregularity: 'Something looks irregular', InconsistentEvidence: 'Evidence does not match the report',
};

export type Fee = {
  id: number; supplier: string; invoice: string; description: string; amount: number; incurredOn: string; status: string; recordedBy: string; decidedBy: string | null; note: string; canDecide: Can; canWithdraw: Can; canReverse: Can;
};
export type ClaimCosts = { fees: Fee[]; approved: number; waiting: number; canRecord: Can; handling: { staff: number; fees: number; total: number; paid: number } | null };
export type QuoteRow = { id: number; reference: string; kind: string; product: Product; customer: string; address: string; sumInsured: number; premium: number; status: string; expired: boolean; preparedAt: string; startsOn: string };
export type Quote = {
  id: number; reference: string; kind: 'New' | 'Change' | 'Renewal'; status: string; outdated: string | null; customer: { id: number; name: string }; policy: { id: number; number: string } | null;
  product: Product; insuredItem: string; youngestDriver: number | null; businessUse: boolean; parkedOnStreet: boolean; modified: boolean; alarm: boolean; yearBuilt: number; construction: string; floodRisk: string; occupancy: string; declaredClaims: number; knownClaims: number; sumInsured: number; excess: number; startsOn: string; endsOn: string;
  premium: number; lines: { label: string; amount: number }[]; adjustment: number | null; conditions: string; referralReasons: string[]; preparedBy: string; preparedAt: string; decidedBy: string | null; decidedAt: string | null;
  decisionReason: string; delegationReference: string; validUntil: string | null; closingNote: string; waitingFor: string[]; excesses: number[]; canDecide: Can; canAccept: Can; canWithdraw: Can;
};
export type Terms = { number: number; from: string; sumInsured: number; excess: number; premium: number; conditions: string; quoteId: number | null };
export type Policy = {
  id: number; number: string; customer: { id: number; name: string }; insuredItem: string; startsOn: string; endsOn: string; state: string; cancelReason: string; refund: number | null; renewedAs: { id: number; number: string } | null;
  now: Terms; versions: Terms[]; risk: { yearBuilt: number; construction: string; floodRisk: string; occupancy: string; youngestDriver: number | null; businessUse: boolean; parkedOnStreet: boolean; modified: boolean; alarm: boolean } | null; product: Product; excesses: number[]; canChange: Can; canRenew: Can; canCancel: Can;
};

export const QUOTE: Record<string, string> = { Referred: 'With an underwriter', Ready: 'Ready to offer', Declined: 'Declined by the underwriter', Accepted: 'Accepted', Withdrawn: 'Withdrawn' };
export const KIND: Record<string, string> = { New: 'New policy', Change: 'Change to a policy', Renewal: 'Renewal' };
export type Product = 'House' | 'Contents' | 'Car';
export const PRODUCT: Record<Product, string> = { House: 'House', Contents: 'Home contents', Car: 'Car' };
export const CONSTRUCTION: [string, string][] = [['Timber', 'Timber'], ['Brick', 'Brick'], ['Concrete', 'Concrete'], ['Other', 'Something else']];
export const FLOOD: [string, string][] = [['None', 'No known risk'], ['Some', 'Some risk'], ['High', 'High risk'], ['Unknown', 'Not known']];
export const OCCUPANCY: [string, string][] = [['Owner', 'The owner lives there'], ['Tenant', 'It is rented out'], ['Empty', 'It is empty']];
/** A policy cancelled from its first day never covered anything. */
export const period = (p: { startsOn: string; endsOn: string }) => p.endsOn <= p.startsOn ? 'Never started' : `${day(p.startsOn)} to ${lastDay(p.endsOn)}`;
/** The last day of cover. The stored end is the day after it. */
export const lastDay = (endsOn: string) => day(new Date(Date.parse(endsOn + 'T12:00:00Z') - 86400000).toISOString().slice(0, 10));
export const month = (first: string) => new Intl.DateTimeFormat('en-NZ', { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(first + 'T12:00:00Z'));
export const clock = (t: string) => t.slice(0, 5);
export const duration = (minutes: number) => [minutes >= 60 && `${Math.floor(minutes / 60)} h`, minutes % 60 > 0 && `${minutes % 60} min`].filter(Boolean).join(' ') || '0 h';
export const hours = (n: number) => `${Number(n.toFixed(2))} ${n === 1 ? 'hour' : 'hours'}`;
export const weekday = (date: string) => new Intl.DateTimeFormat('en-NZ', { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' }).format(new Date(date + 'T12:00:00Z'));
