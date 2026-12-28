'use client';

import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { createContext, useContext, useEffect, useState, type ReactNode } from 'react';
import { ApiError, get, post, type Me } from '@/lib/api';

const MeContext = createContext<Me | null>(null);
export const useMe = () => useContext(MeContext)!;

const ASSISTANT = process.env.NEXT_PUBLIC_ASSISTANT_URL ?? 'http://127.0.0.1:8765/';

/** The page frame for everyone who is signed in. */
export default function Shell({ children }: { children: ReactNode }) {
  const [me, setMe] = useState<Me | null>(null);
  const [problem, setProblem] = useState('');
  const [notice, setNotice] = useState('');
  const path = usePathname();
  const router = useRouter();
  const [menu, setMenu] = useState(false);

  useEffect(() => {
    get<Me>('/me').then(setMe).catch((e: ApiError) => (e.status === 401 ? router.replace('/login') : setProblem(e.message)));
  }, [router]);

  // The policy assistant is a separate program, so check that it is running before opening it.
  async function askPolicy() {
    setNotice('');
    try {
      await fetch(ASSISTANT, { mode: 'no-cors', cache: 'no-store' });
      window.open(ASSISTANT, '_blank', 'noopener');
    } catch {
      setNotice('The policy assistant is not running. Start it from the WorkforceIQ folder with: python3 -B demo/server.py');
    }
  }

  async function signOut() {
    try { await post('/auth/logout'); } catch { /* the sign-in page is the right place either way */ }
    location.assign('/login');
  }

  if (problem) return <main><h1>WorkforceIQ is not available</h1><p className="warn">{problem}</p></main>;
  if (!me) return <main><p className="soft">Loading</p></main>;
  const admin = me.position === 'SystemAdministrator';
  const groups: [string, [string, string, boolean][]][] = [
    ['', [['/', 'Home', !admin], ['/hours', 'Hours', !admin]]],
    ['Insurance', [['/customers', 'Customers', me.seesCustomers], ['/quotes', 'Quotes', me.seesQuotes], ['/claims', 'Claims', me.seesClaims]]],
    ['Finance', [['/costs', 'Costs and budgets', me.seesCosts], ['/ledger', 'Accounts', me.seesLedger]]],
    ['Results', [['/reports', 'Reports', me.seesReports], ['/forecasts', 'Forecasts', me.seesReports]]],
    ['System', [['/people', 'People', admin]]],
  ];
  const here = (href: string) => (href === '/' ? path === '/' : path === href || path.startsWith(href + '/'));

  return (
    <MeContext value={me}>
      <header className="top">
        <Link href="/" className="brand">WorkforceIQ</Link>
        <button type="button" className="plain-button menu-button" aria-expanded={menu} aria-controls="menu" onClick={() => setMenu(!menu)}>Menu</button>
        <p className="who">{me.name}, {me.title} <button type="button" className="link" onClick={signOut}>Sign out</button></p>
      </header>
      <div className="frame">
      <nav id="menu" className={menu ? 'side open' : 'side'} aria-label="Main">
        {groups.map(([name, links]) => links.some(l => l[2]) && <div key={name}>{name && <p>{name}</p>}<ul>{links.map(([href, text, show]) => show && <li key={href}><Link href={href} aria-current={here(href) ? 'page' : undefined} onClick={() => setMenu(false)}>{text}</Link></li>)}</ul></div>)}
        {!admin && <div><p>Help</p><button type="button" onClick={askPolicy}>Ask about a policy</button></div>}
      </nav>
      <div className="content">
      {notice && <p className="notice" role="status">{notice}</p>}
      {children}
      <footer><p>A demo for a fictional insurer. The people, claims and payments are invented, and no money moves.</p></footer>
      </div>
      </div>
    </MeContext>
  );
}
