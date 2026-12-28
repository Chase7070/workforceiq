'use client';

import { useEffect, useState } from 'react';
import Street from '@/components/Street';
import { Form, words } from '@/components/Form';
import { get, post, type Me } from '@/lib/api';

const TITLES: Record<string, string> = {
  CustomerServiceOfficer: 'Customer Service Officer', ClaimsOfficer: 'Claims Officer', ClaimsManager: 'Claims Manager', HeadOfClaims: 'Head of Claims', ExecutiveApprover: 'Executive Approver',
  FinanceOfficer: 'Finance Officer', FinanceManager: 'Finance Manager', HeadOfFinance: 'Head of Finance', SystemAdministrator: 'System Administrator', Underwriter: 'Underwriter', HeadOfUnderwriting: 'Head of Underwriting',
};
const ORDER = ['CustomerServiceOfficer', 'Underwriter', 'HeadOfUnderwriting', 'ClaimsOfficer', 'ClaimsManager', 'HeadOfClaims', 'ExecutiveApprover', 'FinanceOfficer', 'FinanceManager', 'HeadOfFinance', 'SystemAdministrator'];

export default function Login() {
  const [people, setPeople] = useState<{ email: string; name: string; position: string }[]>([]);
  const [email, setEmail] = useState('');
  // Only answers on a development machine. Elsewhere the list stays empty.
  useEffect(() => { get<typeof people>('/auth/demo-accounts').then(p => setPeople([...p].sort((a, b) => ORDER.indexOf(a.position) - ORDER.indexOf(b.position)))).catch(() => {}); }, []);

  async function signIn(form: FormData) {
    const me = await post<Me>('/auth/login', { email: words(form, 'email'), password: String(form.get('password') ?? '') });
    location.assign(me.position === 'SystemAdministrator' ? '/people' : '/');
  }

  return (
    <>
      <div className="band">
        <h1>Home and car insurance, from the first quote to the last payment</h1>
        <Street />
      </div>
      <main className="signin">
        <section>
          <h2>Sign in</h2>
          <Form submit={signIn} button="Sign in">
            <div><label htmlFor="email">Work email</label><input id="email" name="email" type="email" required autoComplete="username" value={email} onChange={e => setEmail(e.target.value)} /></div>
            <div><label htmlFor="password">Password</label><input id="password" name="password" type="password" required autoComplete="current-password" /></div>
          </Form>
        </section>
        {people.length > 0 && (
          <section style={{ marginTop: 0 }}>
            <h2>Demo people</h2>
            <p className="soft">Pick someone to fill in their email. The shared demo password is in the run guide.</p>
            <ul className="people-list" style={{ marginTop: '1rem' }}>
              {people.map(p => <li key={p.email}><button type="button" className="link" onClick={() => { setEmail(p.email); document.getElementById('password')?.focus(); }}>{p.name}</button> <span className="soft">{TITLES[p.position]}</span></li>)}
            </ul>
          </section>
        )}
      </main>
    </>
  );
}
