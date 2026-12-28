'use client';

import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { Suspense, useEffect, useState } from 'react';
import Pages from '@/components/Pages';
import Shell, { useMe } from '@/components/Shell';
import { day, get, STATUS, type ClaimRow } from '@/lib/api';

export default function Page() { return <Shell><Suspense><Chosen /></Suspense></Shell>; }

/** A link with another choice, or with none, starts the list again. */
function Chosen() {
  const show = useSearchParams().get('show') ?? '';
  return <Claims key={show} show={show} />;
}

type Result = { total: number; page: number; pages: number; rows: ClaimRow[] };

/** The home page opens this list with one of these already chosen. */
const SHOW: Record<string, string> = { open: 'Not closed', mine: 'Not closed, and I am the contact', 'mine-closed': 'Closed this month, and I was the contact', month: 'Registered this month', held: 'On hold', paying: 'With an open payment' };

function Claims({ show }: { show: string }) {
  const me = useMe();
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState(show);
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<Result | null>(null);
  const [problem, setProblem] = useState('');

  useEffect(() => {
    let current = true;
    const wait = setTimeout(() => {
      const query = new URLSearchParams({ page: String(page), ...(search && { search }), ...(status && (status in SHOW ? { show: status } : { status })) });
      get<Result>('/claims?' + query).then(r => { if (current) { setResult(r); setProblem(''); } }).catch(e => { if (current) setProblem(e.message); });
    }, search ? 250 : 0);
    return () => { current = false; clearTimeout(wait); };
  }, [search, status, page]);

  const finance = me.position.includes('Finance');
  return (
    <main>
      <div className="row spread"><h1>Claims</h1>{!finance && <Link href="/claims/new" className="main-button">Register a claim</Link>}</div>
      {finance && <p className="soft" style={{ marginTop: '.6rem' }}>Finance sees a claim once Claims has approved a settlement.</p>}
      <div className="pair" style={{ margin: '1.6rem 0' }}>
        <div><label htmlFor="search">Search by reference, customer or what is insured</label><input id="search" type="search" value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} /></div>
        <div><label htmlFor="status">Stage</label><select id="status" value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="">Every stage</option>{Object.entries(SHOW).map(([k, v]) => <option key={k} value={k}>{v}</option>)}{Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></div>
      </div>
      {problem && <p className="warn" role="alert">{problem}</p>}
      {result && (result.rows.length === 0 ? <p>No claims match.</p> : <>
        <table className="stack">
          <thead><tr><th>Claim</th><th>Customer</th><th>Stage</th><th>Claims contact</th><th>Received</th></tr></thead>
          <tbody>{result.rows.map(c => (
            <tr key={c.id}>
              <td><Link href={`/claims/${c.id}`}>{c.reference}</Link></td>
              <td>{c.customer}<br /><span className="soft small">{c.address}</span></td>
              <td>{STATUS[c.status]}{c.onHold && <><br /><span className="warn">On hold</span></>}</td>
              <td>{c.officer}</td><td>{day(c.receivedOn)}</td>
            </tr>))}
          </tbody>
        </table>
        <Pages page={result.page} pages={result.pages} go={setPage} />
      </>)}
    </main>
  );
}
