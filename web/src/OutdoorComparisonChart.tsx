import { useMemo } from 'react';
import type { EChartsOption } from 'echarts';
import { CustomizableChart } from './charts/CustomizableChart';
import { chartNumber } from './charts/chartFormat';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import type { OutdoorComparisonObservation } from './outdoorTypes';
type Row = { lowerC: number; upperC: number; a?: OutdoorComparisonObservation; b?: OutdoorComparisonObservation };
export default function OutdoorComparisonChart({ rows }: { rows: Row[] }) {
  const language=useLanguage();
  const option=useMemo<EChartsOption>(()=>({animation:false,grid:{left:48,right:12,top:55,bottom:80},legend:{top:0},
    tooltip:{trigger:'axis',renderMode:'richText'},xAxis:{type:'category',data:rows.map(r=>`${chartNumber(r.lowerC)} – < ${chartNumber(r.upperC)} °C`),axisLabel:{rotate:35,interval:0}},
    yAxis:{type:'value',name:t('Heiz-Arbeitszahl'),min:0},series:([{key:'a',label:'Zeitraum A',symbol:'circle',color:'#2563eb'},{key:'b',label:'Zeitraum B',symbol:'diamond',color:'#a855f7'}] as const).map(s=>({
      name:t(s.label),type:'line',symbol:s.symbol,symbolSize:10,connectNulls:false,lineStyle:{opacity:0},itemStyle:{color:s.color},
      data:rows.map(r=>r[s.key]?.bin.energy.performanceFactor??null)}))}),[rows,language]);
  return <CustomizableChart settingsKey="outdoor-comparison" title={t('Heiz-Arbeitszahlen A und B nach Tageswetter')} option={option} height={320}/>;
}
