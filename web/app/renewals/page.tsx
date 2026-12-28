'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import Pages from '@/components/Pages';
import Shell from '@/components/Shell';
import { get, lastDay } from '@/lib/api';

export default function Page() { return <Shell><Renewals /></Shell>; }

type Result = { total: number; page: number; pages: number; rows: { id: number; number: string; customer: string; address: string; endsOn: string }[] };

function Renewals() {
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<Result | null>(null);
  const [problem, setProblem] = useState('');
  useEffect(() => {
    let current = true;
    get<Result>('/renewals?page=' + page).then(r => { if (current) { setResult(r); setProblem(''); } }).catch(e => { if (current) setProblem(e.message); });
    return () => { current = false; };
  }, [page]);

  return (
    <main>
      <h1>Policies that end soon</h1>
      {problem && <p className="warn" role="alert">{problem}</p>}
      {result && (result.total === 0 ? <p>No policy needs a renewal now.</p> : <>
        <p className="soft">{result.total} without an agreed renewal, the earliest first.</p>
        <table className="stack">
          <thead><tr><th>Insured</th><th>Customer</th><th>Policy</th><th>Last day of cover</th></tr></thead>
          <tbody>{result.rows.map(p => <tr key={p.id}><td><Link href={`/policies/${p.id}`}>{p.address}</Link></td><td>{p.customer}</td><td>{p.number}</td><td>{lastDay(p.endsOn)}</td></tr>)}</tbody>
        </table>
        <Pages page={result.page} pages={result.pages} go={setPage} />
      </>)}
    </main>
  );
}
