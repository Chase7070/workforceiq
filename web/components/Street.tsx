// The same street of weatherboard houses as the policy assistant: [x, width, wall height, roof height, wall, roof].
const HOUSES: [number, number, number, number, string, string][] = [[20, 150, 70, 46, '#fff', '#1b1b1b'], [190, 120, 92, 0, '#e4572e', '#1b1b1b'], [330, 170, 64, 58, '#fff', '#2d5d7b'],
  [520, 130, 80, 44, '#f7efe2', '#1b1b1b'], [670, 160, 66, 50, '#2d5d7b', '#1b1b1b'], [850, 120, 96, 0, '#fff', '#e4572e'],
  [990, 170, 70, 56, '#f7efe2', '#2d5d7b'], [1180, 110, 84, 42, '#fff', '#1b1b1b'], [1310, 125, 68, 48, '#e4572e', '#1b1b1b']];

export default function Street() {
  return (
    <svg className="street" viewBox="0 0 1440 170" preserveAspectRatio="xMidYMax slice" aria-hidden="true">
      {HOUSES.map(([x, w, h, r, wall, roof]) => {
        const y = 162 - h;
        const boards = [];
        for (let line = y + 11; line < 160; line += 11) boards.push(<path key={line} d={`M${x} ${line}h${w}`} stroke="#0002" />);
        return (
          <g key={x}>
            {r ? <><rect x={x + w * .72} y={y - r * .95} width={13} height={r} fill="#1b1b1b" /><path d={`M${x - 10} ${y}L${x + w / 2} ${y - r}L${x + w + 10} ${y}Z`} fill={roof} /></>
              : <rect x={x - 6} y={y - 10} width={w + 12} height={12} fill={roof} />}
            <rect x={x} y={y} width={w} height={h} fill={wall} />
            {boards}
            <rect x={x + w * .14} y={y + 18} width={w * .24} height={26} fill={wall === '#2d5d7b' ? '#ffd23f' : '#2d3b45'} stroke="#fff" strokeWidth={3} />
            <rect x={x + w * .62} y={116} width={w * .2} height={46} fill="#1b1b1b" />
          </g>
        );
      })}
      <rect x={0} y={162} width={1440} height={8} fill="#1b1b1b" />
    </svg>
  );
}
