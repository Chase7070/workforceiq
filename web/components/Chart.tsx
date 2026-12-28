'use client';

import { useEffect, useRef, useState } from 'react';

export type ChartData = { title: string; kind: 'columns' | 'line' | 'rows'; unit: 'count' | 'money' | 'days'; labels: string[]; series: { name: string; values: number[] }[]; note: string };

// Checked for colour blindness and contrast on white. The order is fixed, so a colour always means the same series.
const COLORS = ['#1f6fb0', '#e4572e'];
const HEIGHT = 240, TOP = 14, BOTTOM = 26;

const full = (n: number, unit: ChartData['unit']) => unit === 'money' ? 'NZ$' + n.toLocaleString('en-NZ', { maximumFractionDigits: 0 }) : unit === 'days' ? `${n.toFixed(1)} days` : n.toLocaleString('en-NZ');
const tick = (n: number, most: number) => most >= 10_000 && n > 0 ? `${Number((n / 1000).toFixed(1))}K` : n.toLocaleString('en-NZ');

/** Round steps, so the axis reads 0, 20, 40 and not 0, 17, 34. */
function scale(most: number) {
  const rough = Math.max(most, 1) / 4;
  const power = 10 ** Math.floor(Math.log10(rough));
  const step = Math.max(1, [1, 2, 2.5, 5, 10].map(n => n * power).find(n => n >= rough)!);
  const top = Math.ceil(Math.max(most, 1) / step) * step;
  return { top, ticks: Array.from({ length: Math.round(top / step) + 1 }, (_, i) => i * step) };
}

export default function Chart({ data }: { data: ChartData }) {
  const [table, setTable] = useState(false);
  const empty = data.series.every(s => s.values.every(v => v === 0));
  return (
    <figure className="chart">
      <figcaption><h3>{data.title}</h3>{!empty && <button type="button" className="link small" onClick={() => setTable(!table)}>{table ? 'Show as a chart' : 'Show as a table'}</button>}</figcaption>
      {empty ? <p className="soft">Nothing to show yet.</p> : table ? <Table data={data} /> : data.kind === 'rows' ? <Rows data={data} /> : <Plot data={data} />}
      <p className="soft small">{data.note}</p>
    </figure>
  );
}

function Table({ data }: { data: ChartData }) {
  return (
    <div className="scroll"><table>
      <thead><tr><th>{data.kind === 'rows' ? 'Group' : 'Month'}</th>{data.series.map(s => <th key={s.name} className="number">{s.name}</th>)}</tr></thead>
      <tbody>{data.labels.map((l, i) => <tr key={l}><td>{l}</td>{data.series.map(s => <td key={s.name} className="number">{full(s.values[i], data.unit)}</td>)}</tr>)}</tbody>
    </table></div>
  );
}

function Rows({ data }: { data: ChartData }) {
  const values = data.series[0].values;
  const most = Math.max(...values, 1);
  return <ul className="ranks">{data.labels.map((l, i) => <li key={l}><span>{l}</span><span className="rank"><i style={{ width: `calc((100% - 5.5rem) * ${values[i] / most})` }} />{full(values[i], data.unit)}</span></li>)}</ul>;
}

function Plot({ data }: { data: ChartData }) {
  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(0);
  const [at, setAt] = useState<number | null>(null);
  useEffect(() => {
    const watch = new ResizeObserver(([e]) => setWidth(Math.floor(e.contentRect.width)));
    watch.observe(box.current!);
    return () => watch.disconnect();
  }, []);

  const { top, ticks } = scale(Math.max(...data.series.flatMap(s => s.values)));
  const left = 46, plot = Math.max(0, width - left - 14), band = plot / data.labels.length, floor = HEIGHT - BOTTOM;
  const x = (i: number) => left + band * (i + .5);
  const y = (v: number) => floor - (v / top) * (floor - TOP);
  const bar = Math.min(24, Math.max(3, (band * .7 - 2 * (data.series.length - 1)) / data.series.length));
  const every = Math.ceil(52 / Math.max(band, 1));

  return (
    <div>
      {data.series.length > 1 && <ul className="legend">{data.series.map((s, i) => <li key={s.name}><i style={{ background: COLORS[i] }} />{s.name}</li>)}</ul>}
      <div ref={box} className="plot" onPointerLeave={() => setAt(null)}>
        {width > 0 && <svg width={width} height={HEIGHT} role="img" aria-label={`${data.title}. The same numbers are in the table view.`}
          onPointerMove={e => { const i = Math.floor((e.clientX - e.currentTarget.getBoundingClientRect().left - left) / band); setAt(i >= 0 && i < data.labels.length ? i : null); }}>
          {ticks.map(t => <g key={t}><path d={`M${left} ${y(t)}H${left + plot}`} stroke={t === 0 ? '#1b1b1b' : '#e2e2e2'} /><text x={left - 8} y={y(t) + 4} textAnchor="end">{tick(t, top)}</text></g>)}
          {data.labels.map((l, i) => (data.labels.length - 1 - i) % every === 0 && <text key={l} x={x(i)} y={HEIGHT - 6} textAnchor="middle">{l}</text>)}
          {at !== null && <rect x={left + band * at} y={TOP} width={band} height={floor - TOP} fill="#1b1b1b" opacity={.06} />}
          {data.kind === 'columns' && data.series.map((s, k) => s.values.map((v, i) => {
            const h = floor - y(v), r = Math.min(4, h, bar / 2), from = x(i) - (bar * data.series.length + 2 * (data.series.length - 1)) / 2 + k * (bar + 2);
            return h > 0 && <path key={`${k}-${i}`} d={`M${from} ${floor}V${floor - h + r}q0 ${-r} ${r} ${-r}H${from + bar - r}q${r} 0 ${r} ${r}V${floor}Z`} fill={COLORS[k]} />;
          }))}
          {data.kind === 'line' && data.series.map((s, k) => <g key={s.name}><polyline points={s.values.map((v, i) => `${x(i)},${y(v)}`).join(' ')} fill="none" stroke={COLORS[k]} strokeWidth={2} strokeLinejoin="round" />
            {s.values.map((v, i) => <circle key={i} cx={x(i)} cy={y(v)} r={4} fill={COLORS[k]} stroke="#fff" strokeWidth={2} />)}</g>)}
        </svg>}
        {at !== null && <div className="tip" style={x(at) > width / 2 ? { right: width - x(at) + band / 2 + 6 } : { left: x(at) + band / 2 + 6 }}><p>{data.labels[at]}</p>{data.series.map((s, i) => <p key={s.name}><i style={{ background: COLORS[i] }} /><strong>{full(s.values[at], data.unit)}</strong> {data.series.length > 1 && s.name}</p>)}</div>}
      </div>
    </div>
  );
}
