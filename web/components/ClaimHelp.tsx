'use client';

import { useEffect, useId, useState } from 'react';
import { get, post } from '@/lib/api';

type Facts = { facts: string[]; questions: string[]; role: string; mine: boolean };
type Answer = { status: string; conclusion: string; next_step: string; sources: { ref: string; title: string }[]; unverified: string[] };
type Turn = { question: string; answer?: Answer; problem?: string };

/** The rules for this claim, worked out by the system, and a place to ask the policy assistant. */
export default function ClaimHelp({ claim, changed }: { claim: number; changed: unknown }) {
  const id = useId();
  const [facts, setFacts] = useState<Facts | null>(null);
  const [turns, setTurns] = useState<Turn[]>([]);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [section, setSection] = useState<{ ref: string; document: string; text: string } | null>(null);
  const [problem, setProblem] = useState('');
  useEffect(() => { get<Facts>(`/claims/${claim}/help`).then(setFacts).catch(e => setProblem(e.message)); }, [claim, changed]);

  async function ask() {
    const question = text.trim();
    if (!question || busy) return;
    setBusy(true);
    setSection(null);
    setTurns(t => [...t, { question }]);
    let result: Partial<Turn>;
    try { result = { answer: await post<Answer>(`/claims/${claim}/help`, { question }) }; setText(''); }
    catch (e) { result = { problem: (e as Error).message }; }
    setTurns(t => [...t.slice(0, -1), { question, ...result }]);
    setBusy(false);
  }

  async function read(ref: string) {
    setProblem('');
    try { setSection(await post(`/claims/${claim}/help/section`, { ref })); } catch (e) { setProblem((e as Error).message); }
  }

  async function restart() {
    try { await post(`/claims/${claim}/help/new`); setTurns([]); setSection(null); setProblem(''); } catch (e) { setProblem((e as Error).message); }
  }

  if (!facts) return problem ? <p className="warn">{problem}</p> : null;
  return (
    <section>
      <h2>Rules and help</h2>
      {facts.facts.length > 0 && <ul className="facts-list">{facts.facts.map(f => <li key={f}>{f}</li>)}</ul>}

      <h3 style={{ marginTop: '1.4rem' }}>Ask about a policy</h3>
      <div aria-live="polite">{turns.map((t, i) => (
        <div className="entry" key={i}>
          <p><strong>{t.question}</strong></p>
          {t.answer ? <>
            <p>{t.answer.conclusion}</p>
            {t.answer.next_step && <p>{t.answer.next_step}</p>}
            {t.answer.sources.length > 0 && <p className="small">From {t.answer.sources.map((s, n) => <span key={s.ref}>{n > 0 && ', '}<button type="button" className="link" onClick={() => read(s.ref)}>{s.ref}</button></span>)}</p>}
            {t.answer.unverified.length > 0 && <p className="warn small">Not checked: the answer also mentions {t.answer.unverified.join(', ')}, which was not among the texts it was given.</p>}
          </> : t.problem ? <p className="warn" role="alert">{t.problem}</p> : <p className="soft">Looking it up. This can take up to a minute.</p>}
        </div>))}</div>
      {section && <div className="source"><p><strong>{section.ref}</strong></p><p style={{ whiteSpace: 'pre-line' }}>{section.text}</p><button type="button" className="link" onClick={() => setSection(null)}>Close</button></div>}

      <form className="form" style={{ marginTop: '.8rem' }} onSubmit={e => { e.preventDefault(); ask(); }}>
        {turns.length === 0 && <ul className="small" style={{ display: 'grid', gap: '.4rem' }}>{facts.questions.map(q => <li key={q}><button type="button" className="link" style={{ textAlign: 'left' }} onClick={() => setText(q)}>{q}</button></li>)}</ul>}
        <div><label htmlFor={id}>Your question</label><textarea id={id} value={text} maxLength={1000} rows={3} onChange={e => setText(e.target.value)} /></div>
        <div className="row"><button className="plain-button" disabled={busy || !text.trim()}>{busy ? 'Looking it up' : 'Ask'}</button>{turns.length > 0 && !busy && <button type="button" className="link" onClick={restart}>Start again</button>}</div>
      </form>
      <p className="soft small" style={{ marginTop: '.8rem' }}>The assistant only gets your question and answers for a {facts.role}{facts.mine ? '' : ', the closest job it knows'}. It does not see this claim and it can be wrong. For amounts and approvals, use the points above.</p>
      {problem && <p className="warn" role="alert">{problem}</p>}
    </section>
  );
}
