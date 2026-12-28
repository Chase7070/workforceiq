'use client';

import { useId, useRef, useState, type FormEvent, type ReactNode } from 'react';

type FieldProps = { label: string; hint?: string; name: string; required?: boolean; defaultValue?: string };

export function Text({ label, hint, required = true, type = 'text', ...rest }: FieldProps & { type?: string; min?: string; max?: string; step?: string }) {
  const id = useId();
  return <div><label htmlFor={id}>{label}{hint && <span className="hint">{hint}</span>}</label><input id={id} type={type} required={required} autoComplete="off" {...rest} /></div>;
}

export function Money(props: FieldProps) {
  return <Text {...props} hint={props.hint ?? 'In New Zealand dollars, for example 15000 or 4250.50'} />;
}

export function Area({ label, hint, required = true, ...rest }: FieldProps) {
  const id = useId();
  return <div><label htmlFor={id}>{label}{hint && <span className="hint">{hint}</span>}</label><textarea id={id} required={required} maxLength={2000} {...rest} /></div>;
}

export function Choice({ label, hint, options, required = true, ...rest }: FieldProps & { options: [string, string][] }) {
  const id = useId();
  return <div><label htmlFor={id}>{label}{hint && <span className="hint">{hint}</span>}</label>
    <select id={id} required={required} {...rest} defaultValue={rest.defaultValue ?? ''}><option value="" disabled>Choose one</option>{options.map(([value, text]) => <option key={value} value={value}>{text}</option>)}</select></div>;
}

export function Check({ label, name, on }: { label: string; name: string; on?: boolean }) {
  return <label className="check"><input type="checkbox" name={name} defaultChecked={on} />{label}</label>;
}

/** Reads an amount exactly as typed. It never rounds: the server refuses anything finer than a cent. */
export function amount(form: FormData, name: string): number | null {
  const text = String(form.get(name) ?? '').trim().replace(/^NZ\$\s*/i, '');
  if (text === '') return null;
  // A comma may only separate thousands. 5000,01 could mean two things, so the person has to say which.
  if (!/^-?(\d+|\d{1,3}(,\d{3})+)(\.\d+)?$/.test(text)) throw new Error('Enter the amount with a full stop before the cents, for example 15000 or 4,250.50.');
  return Number(text.replace(/,/g, ''));
}

export const words = (form: FormData, name: string) => String(form.get(name) ?? '').trim();

/** A form that keeps what was typed if the server refuses, and cannot be sent twice. */
export function Form({ submit, button, children, cancel }: { submit: (form: FormData, requestId: string) => Promise<void>; button: string; children?: ReactNode; cancel?: () => void }) {
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState('');
  const request = useRef('');

  async function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const form = new FormData(event.currentTarget);
    setBusy(true);
    setProblem('');
    request.current ||= crypto.randomUUID();
    try {
      await submit(form, request.current);
      request.current = '';
      cancel?.();
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="form" onSubmit={send}>
      {children}
      {problem && <p className="warn" role="alert">{problem}</p>}
      <div className="row"><button className="main-button" disabled={busy}>{busy ? 'Saving' : button}</button>{cancel && <button type="button" className="link" onClick={cancel}>Cancel</button>}</div>
    </form>
  );
}

/** A button that opens its form in place. */
export function Reveal({ label, children, main, quiet }: { label: string; main?: boolean; quiet?: boolean; children: (close: () => void) => ReactNode }) {
  const [open, setOpen] = useState(false);
  if (!open) return <button type="button" className={main ? 'main-button' : quiet ? 'link' : 'plain-button'} onClick={() => setOpen(true)}>{label}</button>;
  return <div style={{ flexBasis: '100%' }}><h3 style={{ marginBottom: '.8rem' }}>{label}</h3>{children(() => setOpen(false))}</div>;
}
