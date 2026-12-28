'use client';

import type { Suggestions } from '@/lib/api';

/** The people who may take a task, the best fit first. The program only suggests: the manager chooses. */
export default function Suggest({ from, label }: { from: Suggestions; label: string }) {
  return (
    <fieldset className="suggest">
      <legend>{label}</legend>
      {from.people.length === 0 && <p>Nobody else who may do this is at work when it is due.</p>}
      {from.people.map((p, n) => (
        <label key={p.id}>
          <input type="radio" name="to" value={p.id} defaultChecked={n === 0} required />
          <span><strong>{p.name}</strong>, {p.position}{n === 0 && <em>Suggested</em>}<br /><span className="soft">{p.why}</span></span>
        </label>))}
      {from.away.length > 0 && <p className="soft">Away then: {from.away.join(', ')}.</p>}
    </fieldset>
  );
}
