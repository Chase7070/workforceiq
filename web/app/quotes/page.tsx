'use client';

import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { Suspense, useEffect, useState } from 'react';
import Pages from '@/components/Pages';
import Shell from '@/components/Shell';
import { day, get, KIND, money, PRODUCT, QUOTE, type QuoteRow } from '@/lib/api';

export default function Page() { return <Shell><Suspense><Chosen /></Suspense></Shell>; }

/** A link with another choice, or with none, starts the list again. */
function Chosen() {
  const show = useSearchParams().get('show') ?? '';
  return <Quotes key={show} show={show} />;
}

type Result = { total: number; page: number; pages: number; rows: QuoteRow[] };

/** The home page opens this list with one of these already chosen. */
const SHOW: Record<string, string> = { offered: 'Offers a customer can still accept', referred: 'Waiting for an underwriter, start date not passed' };

function Quotes({ show }: { show: string }) {
  const [status, setStatus] = useState(show);
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<Result | null>(null);
  const [problem, setProblem] = useState('');
  useEffect(() => {
    let current = true;
    get<Result>('/quotes?' + new URLSearchParams({ page: String(page), ...(status && (status in SHOW ? { show: status } : { status })) })).then(r => { if (current) { setResult(r); setProblem(''); } }).catch(e => { if (current) setProblem(e.message); });
    return () => { current = false; };
  }, [status, page]);

  return (
    <main>
      <h1>Quotes</h1>
      <div style={{ margin: '1.6rem 0', maxWidth: 340 }}><label htmlFor="status">Show</label><select id="status" value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="">All quotes</option>{Object.entries(SHOW).map(([k, v]) => <option key={k} value={k}>{v}</option>)}{Object.entries(QUOTE).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></div>
      {problem && <p className="warn" role="alert">{problem}</p>}
      {result && (result.rows.length === 0 ? <p>{status ? 'No quotes match.' : 'No quotes yet. Customer Service starts one from the customer’s page.'}</p> : <>
        <table className="stack">
          <thead><tr><th>Insured</th><th>Customer</th><th>Price a year</th><th>Stage</th><th>Cover from</th></tr></thead>
          <tbody>{result.rows.map(q => (
            <tr key={q.id}>
              <td><Link href={`/quotes/${q.id}`}>{q.address}</Link><br /><span className="soft small">{q.reference}, {PRODUCT[q.product].toLowerCase()}, {KIND[q.kind].toLowerCase()}</span></td>
              <td>{q.customer}</td><td>{money(q.premium)}</td><td>{q.expired ? <span className="warn">Out of date</span> : QUOTE[q.status]}</td><td>{day(q.startsOn)}</td>
            </tr>))}
          </tbody>
        </table>
        <Pages page={result.page} pages={result.pages} go={setPage} />
      </>)}
    </main>
  );
}
