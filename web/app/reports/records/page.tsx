'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import Shell from '@/components/Shell';
import { day, get } from '@/lib/api';

export default function Page() { return <Shell><Records /></Shell>; }

type Data = { title: string; columns: string[]; rows: { link: string | null; cells: string[] }[]; cut: boolean };
const NOW = ['open-claims', 'held-claims', 'overdue', 'open-payments'];

function Records() {
  const [query, setQuery] = useState('');
  const [data, setData] = useState<Data | null>(null);
  const [problem, setProblem] = useState('');
  const [shown, setShown] = useState(100);
  useEffect(() => {
    const q = new URLSearchParams(location.search).toString();
    setQuery(q);
    get<Data>('/reports/detail?' + q).then(setData).catch(e => setProblem(e.message));
  }, []);
  const about = new URLSearchParams(query);
  const number = (column: string) => column.endsWith('NZD') ? 'number' : undefined;
  return (
    <main>
      <p><Link href="/reports">Reports</Link></p>
      {problem && <><h1>Records</h1><p className="warn" role="alert">{problem}</p></>}
      {data && <>
        <div className="row spread"><h1>{data.title}</h1>{data.rows.length > 0 && <a className="plain-button" href={`/api/v1/reports/detail.csv?${query}`} download>Download for Excel</a>}</div>
        <p className="soft" style={{ margin: '.6rem 0 1.4rem' }}>{data.rows.length} {data.rows.length === 1 ? 'record' : 'records'}{NOW.includes(about.get('what')!) ? ', as of now' : `, ${day(about.get('from')!)} to ${day(about.get('to')!)}`}.{data.cut && ' Only the newest 2,000 are listed. Choose a shorter period to see them all.'}</p>
        {data.rows.length > 0 && <div className="scroll"><table>
          <thead><tr>{data.columns.map(c => <th key={c} className={number(c)}>{c}</th>)}</tr></thead>
          <tbody>{data.rows.slice(0, shown).map((r, i) => <tr key={i}>{r.cells.map((c, n) => <td key={n} className={number(data.columns[n])}>{n === 0 && r.link ? <Link href={r.link}>{c}</Link> : number(data.columns[n]) ? Number(c).toLocaleString('en-NZ', { minimumFractionDigits: 2 }) : c}</td>)}</tr>)}</tbody>
        </table></div>}
        {data.rows.length > shown && <p style={{ marginTop: '1rem' }}><button type="button" className="plain-button" onClick={() => setShown(shown + 200)}>Show more</button></p>}
      </>}
    </main>
  );
}
