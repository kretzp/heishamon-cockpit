import { memo } from 'react';
import { families, layout, type ResolvedProfile } from './plantHousing';

function Fan({ x, y, radius }: { x: number; y: number; radius: number }) {
  return <>
    <circle cx={x} cy={y} r={radius} className="housing-face" />
    <g className="rotor-anchor" transform={`translate(${x} ${y})`}>
      <g className="fan"><g transform={`scale(${radius / 60})`}>
        <path className="housing-blade" d="M0 -4 C-40 -40 28 -48 6 -5 C48 -28 45 40 5 6 C24 48 -45 40 -6 3 C-48 24 -40 -45 0 -4" />
      </g></g>
    </g>
    {[1, 2, 3, 4].map(n => <circle key={n} cx={x} cy={y} r={radius * n / 5} className="housing-grille" />)}
    <circle cx={x} cy={y} r={radius * .13} className="housing-face" />
  </>;
}

function indoor(profile: ResolvedProfile, box: ReturnType<typeof layout>['indoor']) {
  if (!box) return null;
  const { x, y, width, height } = box;
  const modern = ['K', 'L', 'M'].includes(profile.generation);
  const displayWidth = modern ? width - 4 : width * .34;
  return <g className="housing-indoor">
    <rect x={x} y={y} width={width} height={height} rx="3" className="housing-face" />
    <path d={`M${x + 1} ${y + height * .43} H${x + width - 1}`} className="housing-seam" />
    <rect x={modern ? x + 2 : x + width - displayWidth - 3} y={y + 12} width={displayWidth} height="7" rx="1" className="housing-display" />
  </g>;
}

function hydraulicCircuit(profile: ResolvedProfile, geometry: ReturnType<typeof layout>) {
  const { outdoor, indoor: module, pump } = geometry;
  const owner = module || outdoor;
  const supplyY = owner.y + owner.height * .48;
  const returnY = pump.y;
  const heatX = owner.x + owner.width * .26;
  const edge = owner.x + owner.width;
  const hydraulicSplit = ['l', 'm'].includes(profile.family);
  const waterStart = module && hydraulicSplit ? outdoor.x + outdoor.width * .82 : heatX;
  const hot = `M${waterStart} ${supplyY} H${edge + 17} V205 H300`;
  const cold = `M300 325 H${edge + 20} V${returnY} H${waterStart}`;
  const exchangerX = module && hydraulicSplit ? waterStart : heatX;
  const right = outdoor.x + outdoor.width;
  const sourceY = outdoor.y + outdoor.height * .45;
  const refrigerant = module && !hydraulicSplit ? [
    `M${right} ${sourceY} H${right + 10} V${supplyY} H${heatX}`,
    `M${heatX} ${returnY} H${right + 16} V${sourceY + 12} H${right}`
  ] : [];
  return <g className="housing-circuit">
    <path d={hot} className="pipe hot housing-water" /><path d={hot} className="flow hot housing-water" />
    <path d={cold} className="pipe cold housing-water" /><path d={cold} className="flow cold housing-water" />
    {refrigerant.flatMap(path => [
      <path key={path} d={path} className="housing-refrigerant" />,
      <path key={'flow'+path} d={path} className="flow housing-refrigerant-flow" />
    ])}
    <rect x={exchangerX - 5} y={supplyY - 6} width="10" height={returnY - supplyY + 12} rx="2" className="housing-exchanger" />
    {profile.known && <g data-pump-location={module ? 'indoor' : 'outdoor'}>
      <circle cx={pump.x} cy={pump.y} r={pump.radius} className="housing-pump-face" />
      <g className="rotor-anchor" transform={`translate(${pump.x} ${pump.y})`}>
        <g className="pump"><path d={`M${-pump.radius * .55} 0 L${pump.radius * .45} ${-pump.radius * .52} V${pump.radius * .52} Z`} fill="var(--primary)" /></g>
      </g>
    </g>}
  </g>;
}

export const PlantHousing = memo(function PlantHousing({ profile }: { profile: ResolvedProfile }) {
  const f = families[profile.family] || families.generic;
  const geometry = layout(profile);
  const { x, y, width, height } = geometry.outdoor;
  const radius = Math.min(width * (f.dark ? .39 : .30), height / (f.fans === 2 ? 4.8 : 2.6));
  const center = x + width * (f.dark ? .5 : .37);
  const centers = f.fans === 2 ? [y + height * .29, y + height * .73] : [y + height * .53];
  const grille = [];
  if (f.grille) {
    for (let line = y + 12; line < 343; line += 6)
      grille.push(<path key={line} d={`M${x + 5} ${line} H${x + width - 5}`} className="housing-front-grille" />);
  }
  return <g>
    <g className={f.dark ? 'housing-shell housing-dark' : 'housing-shell'} data-family={families[profile.family] ? profile.family : 'generic'}>
      <rect x={x} y={y} width={width} height={height} rx="4" className="housing-face" />
      {centers.map(cy => <Fan key={cy} x={center} y={cy} radius={radius} />)}
      {grille}
      {!f.grille && !f.dark && <path d={`M${x + width * .77} ${y + 2} V348`} className="housing-seam" />}
      <path d={`M${x + 10} 350 V356 H${x + 26} V350 M${x + width - 26} 350 V356 H${x + width - 10} V350`} className="housing-face" />
    </g>
    {indoor(profile, geometry.indoor)}
    {hydraulicCircuit(profile, geometry)}
  </g>;
}, (a, b) => a.profile.signature === b.profile.signature && a.profile.family === b.profile.family);
