import type { EChartsOption, LineSeriesOption } from 'echarts';
import type { Preferences } from './metricChartOptions.ts';

// Keep calculated trends, paired bands and event overlays in their original form.
export function customizeSeries(option: EChartsOption, preferences: Preferences): EChartsOption {
  const series = Array.isArray(option.series) ? option.series : option.series ? [option.series] : [];
  return { ...option, series: series.map(series => {
    if (!['line', 'bar', 'scatter'].includes(series.type ?? '') ||
        String(series.id ?? '').startsWith('trend:') || String(series.id ?? '').startsWith('pair:')) return series;
    return { ...series, type: preferences.type, showSymbol: preferences.symbols,
      areaStyle: preferences.area ? { opacity: .16 } : undefined,
      step: preferences.step ? 'end' : false } as LineSeriesOption;
  }) };
}
