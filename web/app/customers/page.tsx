'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import Pages from '@/components/Pages';
import Shell from '@/components/Shell';
import { get } from '@/lib/api';

export default function Page() { return <Shell><Customers /></Shell>; }

type Result = { total: number; page: number; pages: number; canAdd: boolean; rows: { id: number; name: string; email: string; addresses: string[] }[] };

function Customers() {
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<Result | null>(null);
  const [problem, setProblem] = useState('');
  useEffect(() => {
    let current = true;
    const wait = setTimeout(() => {
      get<Result>('/customers?' + new URLSearchParams({ page: String(page), ...(search && { search }) }))
        .then(r => { if (current) { setResult(r); setProblem(''); } }).catch(e => { if (current) setProblem(e.message); });
    }, search ? 250 : 0);
    return () => { current = false; clearTimeout(wait); };
  }, [search, page]);

  return (
    <main>
      <div className="row spread"><h1>Customers</h1>{result?.canAdd && <Link href="/customers/new" className="main-button">Add a customer</Link>}</div>
      <div style={{ margin: '1.6rem 0', maxWidth: 620 }}><label htmlFor="search">Search by name, email, address or policy number</label><input id="search" type="search" value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} /></div>
      {problem && <p className="warn" role="alert">{problem}</p>}
      {result && (result.rows.length === 0 ? <p>No customers match.</p> : <>
        <table className="stack">
          <thead><tr><th>Customer</th><th>Insured</th></tr></thead>
          <tbody>{result.rows.map(c => (
            <tr key={c.id}><td><Link href={`/customers/${c.id}`}>{c.name}</Link><br /><span className="soft small">{c.email}</span></td><td>{c.addresses.length ? c.addresses.map(a => <div key={a}>{a}</div>) : <span className="soft">No current policy</span>}</td></tr>))}
          </tbody>
        </table>
        <Pages page={result.page} pages={result.pages} go={setPage} />
      </>)}
    </main>
  );
}
