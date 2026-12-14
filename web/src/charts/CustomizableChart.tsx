import { useEffect, useMemo, useState, type ComponentProps, type ReactNode } from 'react';
import { ChartFrame } from './LazyChartFrame';
import { ChartSettings } from './ChartSettings';
import { readPreferences, type Preferences } from './metricChartOptions';
import { chartPreferencesChanged } from './useChartPreferences';
import { customizeSeries } from './chartCustomization';

interface CustomizableChartProps extends ComponentProps<typeof ChartFrame> {
  settingsKey: string;
  states?: boolean;
  heights?: number[];
  children?: ReactNode;
}
export function CustomizableChart({ settingsKey, states = false, heights = [320, 480, 640, 960],
  height = 640, option, children, ...props }: CustomizableChartProps) {
  const key = 'view.' + settingsKey;
  const [preferences, setPreferences] = useState(() => readPreferences(key, height, heights));
  const [notice, setNotice] = useState('');
  // Keep ECharts hover state when the dashboard re-renders without changing the chart.
  const customized = useMemo(() => states ? option : customizeSeries(option, preferences), [states, option, preferences]);
  const heightValues = heights.join(',');
  useEffect(() => {
    const update = () => setPreferences(readPreferences(key, height, heights));
    const changed = (event: Event) => {
      if (event instanceof StorageEvent ? event.key !== null && event.key !== 'heishamon-cockpit.chart.v1.' + key
        : (event as CustomEvent).detail !== key) return;
      update();
    };
    update();
    window.addEventListener(chartPreferencesChanged, changed);
    window.addEventListener('storage', changed);
    return () => {
      window.removeEventListener(chartPreferencesChanged, changed);
      window.removeEventListener('storage', changed);
    };
  }, [key, height, heightValues]);
  function save(next: Preferences) {
    setPreferences(next);
    try {
      localStorage.setItem('heishamon-cockpit.chart.v1.' + key, JSON.stringify(next));
      window.dispatchEvent(new CustomEvent(chartPreferencesChanged, { detail: key }));
      setNotice('');
    } catch {
      setNotice('Einstellungen gelten nur für diese Sitzung; Browserspeicher nicht verfügbar.');
    }
  }
  return <>
      <ChartFrame {...props} height={preferences.height} renderer={preferences.renderer} advanced={preferences.advanced}
        option={customized} />
    <ChartSettings preferences={preferences} save={save} states={states} showColor={false}
      heights={heights} defaultHeight={height} notice={notice}>{children}</ChartSettings>
  </>;
}
