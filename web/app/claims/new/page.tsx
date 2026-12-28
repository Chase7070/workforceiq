'use client';

import { useRouter } from 'next/navigation';
import { useEffect, useState } from 'react';
import { Area, Check, Choice, Form, Text, words } from '@/components/Form';
import Shell from '@/components/Shell';
import { day, get, lastDay, post, today, type Product } from '@/lib/api';

export default function Page() { return <Shell><Register /></Shell>; }

type Policy = { id: number; number: string; customer: string; product: Product; insuredItem: string; startsOn: string; endsOn: string };

function Register() {
  const router = useRouter();
  const [policies, setPolicies] = useState<Policy[] | null>(null);
  const [policy, setPolicy] = useState('');
  const [problem, setProblem] = useState('');
  useEffect(() => { get<Policy[]>('/policies').then(setPolicies).catch(e => setProblem(e.message)); }, []);

  const product = policies?.find(p => String(p.id) === policy)?.product ?? 'House';

  async function register(form: FormData, requestId: string) {
    const { id } = await post<{ id: number }>('/claims', {
      requestId, policyId: Number(policy), lossDate: words(form, 'lossDate'), whatHappened: words(form, 'whatHappened'), affectedAreas: words(form, 'affectedAreas'), cause: words(form, 'cause'),
      waterDamage: form.has('waterDamage'), plumberAttended: form.has('plumberAttended'), policeReport: form.has('policeReport'), contactChannel: words(form, 'contactChannel'), immediateHelp: words(form, 'immediateHelp'),
    });
    router.push(`/claims/${id}`);
  }

  return (
    <main>
      <h1>Register a claim</h1>
      <p className="soft" style={{ margin: '.7rem 0 1.8rem', maxWidth: '62ch' }}>This records that we received the report. It does not promise that the loss is covered, so please do not tell the customer it is.</p>
      {problem && <p className="warn" role="alert">{problem}</p>}
      {policies && (
        <Form submit={register} button="Register claim">
          <div><label htmlFor="policy">Policy<span className="hint">Check who is calling before you discuss the policy.</span></label><select id="policy" required value={policy} onChange={e => setPolicy(e.target.value)}><option value="" disabled>Choose one</option>
            {policies.map(p => <option key={p.id} value={p.id}>{`${p.customer}, ${p.insuredItem} (${p.number}, ${day(p.startsOn)} to ${lastDay(p.endsOn)})`}</option>)}</select></div>
          <Text name="lossDate" type="date" label="When did it happen?" hint="An approximate date is fine." max={today()} />
          <Area name="whatHappened" label="What happened?" hint="Use the customer's own description." />
          <Text name="affectedAreas" label={product === 'Car' ? 'Which parts of the car are affected?' : product === 'Contents' ? 'Which items are affected?' : 'Which parts of the house are affected?'} />
          <Text name="cause" label="Cause, if known" hint="Leave empty if nobody is sure. It is then recorded as unknown." required={false} />
          <fieldset><legend>What else do we know?</legend>{product !== 'Car' && <Check name="waterDamage" label="This involves water" />}{product === 'House' && <Check name="plumberAttended" label="A plumber has been" />}<Check name="policeReport" label="It was reported to the police" /></fieldset>
          <Choice name="contactChannel" label="How should we contact the customer?" options={[['Email', 'Email'], ['Phone', 'Phone'], ['Post', 'Post']]} />
          <Text name="immediateHelp" label="Any urgent help needed?" required={false} />
        </Form>
      )}
    </main>
  );
}
