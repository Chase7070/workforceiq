'use client';

import { useCallback, useEffect, useState } from 'react';
import Shell from '@/components/Shell';
import { get, post } from '@/lib/api';

export default function Page() { return <Shell><People /></Shell>; }

type Row = { employeeId: number; number: string; name: string; email: string; title: string; department: string; manager: string | null; enabled: boolean; self: boolean };

function People() {
  const [rows, setRows] = useState<Row[] | null>(null);
  const [problem, setProblem] = useState('');
  const [busy, setBusy] = useState(0);
  const load = useCallback(() => get<Row[]>('/people').then(setRows).catch(e => setProblem(e.message)), []);
  useEffect(() => { load(); }, [load]);

  async function change(row: Row) {
    if (row.enabled && !confirm(`Switch off access for ${row.name}? They are signed out at once and their open tasks go to someone else who qualifies.`)) return;
    setBusy(row.employeeId);
    setProblem('');
    try { await post(`/people/${row.employeeId}/access`, { enabled: !row.enabled }); await load(); } catch (e) { setProblem((e as Error).message); }
    setBusy(0);
  }

  return (
    <main>
      <h1>People and access</h1>
      <p className="soft" style={{ margin: '.7rem 0 1.6rem', maxWidth: '62ch' }}>You manage who can sign in. This role does not open claims or payments, and cannot approve anything.</p>
      {problem && <p className="warn" role="alert">{problem}</p>}
      {rows && (
        <table className="stack">
          <thead><tr><th>Employee</th><th>Job</th><th>Reports to</th><th>Access</th></tr></thead>
          <tbody>{rows.map(r => (
            <tr key={r.employeeId}>
              <td>{r.name} <span className="soft small">{r.number}</span><br /><span className="soft small">{r.email}</span></td>
              <td>{r.title}<br /><span className="soft small">{r.department}</span></td>
              <td>{r.manager ?? ''}</td>
              <td>{r.enabled ? 'On' : <span className="warn">Off</span>}{!r.self && <><br /><button type="button" className="link" disabled={busy !== 0} onClick={() => change(r)} aria-label={`Switch ${r.enabled ? 'off' : 'on'} access for ${r.name}`}>Switch {r.enabled ? 'off' : 'on'}</button></>}</td>
            </tr>))}
          </tbody>
        </table>
      )}
    </main>
  );
}
