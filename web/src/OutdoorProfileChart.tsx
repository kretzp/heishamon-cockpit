import { useMemo } from 'react';
import type { EChartsOption } from 'echarts';
import { CustomizableChart } from './charts/CustomizableChart';
import { chartNumber } from './charts/chartFormat';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import type { OutdoorResult } from './outdoorTypes';

export default function OutdoorProfileChart({ result, sourceLabels }: { result: OutdoorResult; sourceLabels?: Record<string,string> }) {
  const language = useLanguage();
  const option = useMemo<EChartsOption>(() => {
    const low = Math.min(...result.bins.map(b => b.lowerC)); const high = Math.max(...result.bins.map(b => b.lowerC));
    const classes = Number.isFinite(low) ? Array.from({ length: Math.round((high-low)/2)+1 }, (_, i) => low+i*2) : [];
    return { animation: false, grid: { left: 48, right: 12, top: 55, bottom: 80 }, legend: { type: 'scroll', top: 0 },
      tooltip: { trigger: 'axis', renderMode: 'richText' },
      xAxis: { type: 'category', data: classes.map(v => `${chartNumber(v)} – < ${chartNumber(v+2)} °C`), axisLabel: { rotate: 35, interval: 0 } },
      yAxis: { type: 'value', name: t('Heiz-Arbeitszahl'), min: 0 },
      series: result.sources.map((s, i) => ({ name: sourceLabels?.[s.id] ?? t('Messkonfiguration {0}', [i+1]), type: 'bar' as const,
        data: classes.map(lower => result.bins.find(b => b.sourceId===s.id && b.lowerC===lower)?.energy.performanceFactor ?? null) })) };
  }, [result, sourceLabels, language]);
  return <CustomizableChart settingsKey="outdoor-efficiency" title={t('Heiz-Arbeitszahl nach Außentemperatur-Tagesmittel')} option={option} height={320} />;
}
