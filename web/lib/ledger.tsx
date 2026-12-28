export const BATCH: Record<string, string> = { Checking: 'Waiting for a check', Accepted: 'Posted', Rejected: 'Refused', Cancelled: 'Cancelled' };

export function Simulated() {
  return <p className="note"><strong>Simulated.</strong> These steps follow how a company sends journals to accounting software. No real accounting system or bank is connected.</p>;
}
