import { weekday, hours } from '@/lib/api';
import type { Day } from '@/lib/work';

/** What is due against the time that is free. Words carry the meaning, the bar only helps the eye. */
export default function Plan({ days }: { days: Day[] }) {
  const most = Math.max(8, ...days.map(d => Math.max(d.due, d.available)));
  return (
    <ul className="plan">{days.map(d => (
      <li key={d.date}>
        <strong>{weekday(d.date)}</strong>
        <span className="bar" aria-hidden="true"><i style={{ width: `${(d.available / most) * 100}%` }} /><b className={d.short > 0 ? 'over' : undefined} style={{ width: `${(d.due / most) * 100}%` }} /></span>
        <span>{hours(d.due)} due, {hours(d.available)} free{d.short > 0 && <span className="warn">. {hours(d.short)} too much by the end of the day</span>}{d.clash && <span className="warn">. Two things overlap</span>}</span>
      </li>))}</ul>
  );
}
