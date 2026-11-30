import { t, text as localizeText, getLocale } from "../i18n/core";
import { useLanguage } from "../i18n/Language";
import { useTheme } from '../Theme';
import { themeChart } from './chartTheme';
import { chartLocales } from './chartLocale';
import * as echarts from 'echarts';
import type { EChartsOption } from 'echarts';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { mergeOptions, parseOptions } from './metricChartOptions';
import { boundedRange, type TimeRange } from './historyRange';
export type ChartSync = {
  group: string;
  domain: TimeRange;
  range: TimeRange;
  onZoom: (range: TimeRange) => void;
};
const groups = new Map<string, number>();
export function ChartFrame({
  option,
  title,
  className = 'history-chart',
  height = 320,
  sync,
  onDateClick,
  renderer = 'svg',
  advanced = '{}'
}: {
  renderer?: 'svg' | 'canvas';
  advanced?: string;
  option: EChartsOption;
  title: string;
  className?: string;
  height?: number;
  sync?: ChartSync;
  onDateClick?: (date: string) => void;
}) {
  const language = useLanguage();
  const element = useRef<HTMLDivElement>(null);
  const chart = useRef<echarts.EChartsType | null>(null);
  const initialize = useRef<() => echarts.EChartsType>(() => { throw new Error('Chart not mounted'); });
  const [error, setError] = useState(false);
  const {
    theme
  } = useTheme();
  const [compact, setCompact] = useState(() => window.matchMedia('(max-width: 650px)').matches);
  useEffect(() => {
    const media = window.matchMedia('(max-width: 650px)');
    const changed = () => setCompact(media.matches);
    media.addEventListener('change', changed);
    return () => media.removeEventListener('change', changed);
  }, []);
  const latest = useRef(sync);
  latest.current = sync;
  const ready = useCallback((chart: echarts.EChartsType) => {
    if (latest.current) {
      chart.group = latest.current.group;
      echarts.connect(chart.group);
    }
  }, []);
  useEffect(() => {
    if (!sync) return;
    const group = sync.group;
    groups.set(group, (groups.get(group) ?? 0) + 1);
    return () => {
      const count = (groups.get(group) ?? 1) - 1;
      if (count === 0) {
        groups.delete(group);
        echarts.disconnect(group);
      } else groups.set(group, count);
    };
  }, [sync?.group]);
  const events = useMemo(() => ({
    click: (event: {
      value?: unknown;
    }) => {
      if (Array.isArray(event.value) && typeof event.value[0] === 'string') onDateClick?.(event.value[0]);
    },
    datazoom: (event: {
      start?: number;
      end?: number;
      batch?: {
        start?: number;
        end?: number;
      }[];
    }) => {
      const s = latest.current;
      const e = event.batch?.[0] ?? event;
      if (!s || e.start === undefined || e.end === undefined) return;
      const width = s.domain.to - s.domain.from;
      const range = boundedRange(Math.round(s.domain.from + width * e.start / 100), Math.round(s.domain.from + width * e.end / 100));
      if (range && range.to - range.from >= 1000) s.onZoom(range);
    }
  }), [onDateClick, language]);
  const configured = useMemo<EChartsOption>(() => !sync ? option : {
    ...option,
    grid: {
      ...option.grid,
      left: compact ? 45 : 65,
      right: compact ? 40 : 60,
      bottom: 90
    },
    xAxis: {
      ...option.xAxis,
      min: sync.domain.from,
      max: sync.domain.to
    },
    dataZoom: [{
      type: 'slider',
      xAxisIndex: 0,
      filterMode: 'none',
      minValueSpan: Math.min(1000, sync.domain.to - sync.domain.from),
      startValue: sync.range.from,
      endValue: sync.range.to,
      realtime: false,
      bottom: 5,
      height: 23,
      showDetail: false,
      showDataShadow: false,
      brushSelect: false
    }, {
      type: 'inside',
      xAxisIndex: 0,
      filterMode: 'none',
      minValueSpan: Math.min(1000, sync.domain.to - sync.domain.from),
      startValue: sync.range.from,
      endValue: sync.range.to,
      zoomOnMouseWheel: 'ctrl',
      moveOnMouseMove: false,
      moveOnMouseWheel: false,
      preventDefaultMouseMove: false,
      throttle: 200
    }]
  }, [option, sync, compact, language]);
  const themed = useMemo(() => mergeOptions(themeChart(configured, theme), parseOptions(advanced)) as EChartsOption, [configured, theme, language, advanced]);
  const currentEvents = useRef(events);
  currentEvents.current = events;
  useEffect(() => {
    initialize.current = () => {
      const instance = echarts.init(element.current!, undefined, { renderer, locale: chartLocales[language] });
      chart.current = instance;
      ready(instance);
      instance.on('click', event => currentEvents.current.click(event));
      instance.on('datazoom', event => currentEvents.current.datazoom(event as Parameters<typeof events.datazoom>[0]));
      return instance;
    };
    initialize.current();
    const observer = new ResizeObserver(() => chart.current?.resize());
    observer.observe(element.current!);
    return () => {
      observer.disconnect();
      chart.current?.dispose();
      chart.current = null;
    };
  }, [renderer, language, sync?.group, ready]);
  useEffect(() => {
    try {
      const instance = chart.current ?? initialize.current();
      instance.setOption(themed, { notMerge: true });
      setError(false);
    } catch {
      // A failed setOption can leave ECharts in its internal update phase.
      // Dispose it so subsequent updates and reset always start with a usable instance.
      chart.current?.dispose();
      chart.current = null;
      setError(true);
    }
  }, [themed, renderer, language, sync?.group]);
  return <>
    {error && <p role="alert" className="warning">{t('Diese Optionskombination kann nicht dargestellt werden. Optionen korrigieren oder Einstellungen zurücksetzen.')}</p>}
    <div ref={element} className={className} role="img" aria-label={localizeText(title)} style={{ height }} />
  </>;
}
