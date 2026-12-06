import { lazy, Suspense, useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import type { TimeRange } from './charts/historyRange';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import './diagnostics.css';

const MetricChartDialog = lazy(() => import('./charts/MetricChartDialog'));
const hour = 3600000;
const phaseLabels = { heating: 'Heizen', hotWater: 'Warmwasser', defrost: 'Abtauen', off: 'Stillstand',
  unknown: 'Betriebsart unbekannt', gap: 'Datenlücke' } as const;
type Phase = { from: number; to: number; phase: keyof typeof phaseLabels };
type Result = {
  starts: number; heatingStarts: number; hotWaterStarts: number; defrostStarts: number; otherStarts: number;
  completeRuns: number; shortestPauseSeconds: number | null; defrosts: number;
  runSeconds: number; heatingSeconds: number; hotWaterSeconds: number; defrostRunSeconds: number; otherRunSeconds: number;
  defrostSeconds: number; unknownCompressorSeconds: number; unknownDefrostSeconds: number;
  timeline: Phase[]; timelineTruncated: boolean;
};
const recently = (hours: number) => {
  const to = Math.floor(Date.now() / 1000) * 1000;
  return { from: to - hours * hour, to };
};
const utcInput = (ms: number) => new Date(ms).toISOString().slice(0, 19);
const duration = (seconds: number | null) => seconds === null ? '—' :
  seconds >= 3600 ? `${chartNumber(seconds / 3600)} h` : seconds >= 60 ? `${chartNumber(seconds / 60)} min` : `${chartNumber(seconds)} s`;

export function WaermewachtCredits() {
  useLanguage();
  return <section className="panel diagnostics-panel">
    <h3>{t('Danksagung an Wärmewacht')}</h3>
    <p>{t('Danke an @n42net und alle Mitwirkenden von Wärmewacht. Das Original für Home Assistant hat diese Diagnose inspiriert.')}</p>
    <div className="diagnostics-links">
      <a href="https://github.com/waermewacht/integration" target="_blank" rel="noopener noreferrer">{t('Wärmewacht auf GitHub')}</a>
      <a href="https://waermewacht.github.io/integration/?lang=de" target="_blank" rel="noopener noreferrer">{t('Wärmewacht ausprobieren')}</a>
    </div>
  </section>;
}

export function DiagnosticsPanel() {
  useLanguage();
  const [range, setRange] = useState(() => recently(24));
  const [from, setFrom] = useState(() => utcInput(range.from));
  const [to, setTo] = useState(() => utcInput(range.to));
  const [error, setError] = useState(false);
  const [rangeError, setRangeError] = useState(false);
  const [result, setResult] = useState<Result | null>(null);
  const [detail, setDetail] = useState<{ key: string; range: TimeRange } | null>(null);
  function choose(next: TimeRange) {
    setRangeError(false);
    setError(false);
    setResult(null);
    setRange(next);
    setFrom(utcInput(next.from));
    setTo(utcInput(next.to));
  }
  useEffect(() => {
    const request = new AbortController();
    const params = new URLSearchParams({ from: new Date(range.from).toISOString(), to: new Date(range.to).toISOString() });
    void sessionFetch('/api/v1/diagnostics/cycles?' + params, { signal: request.signal, cache: 'no-store' })
      .then(async response => {
        if (!response.ok) throw new Error();
        const data = await response.json() as Result;
        if (!request.signal.aborted) setResult(data);
      }).catch(() => { if (!request.signal.aborted) setError(true); });
    return () => request.abort();
  }, [range]);

  const availableSeconds = (range.to - range.from) / 1000;
  const compressorKnown = result !== null && result.unknownCompressorSeconds < availableSeconds;
  const defrostKnown = result !== null && result.unknownDefrostSeconds < availableSeconds;
  const count = (value: number, known: boolean) => known ? chartNumber(value) : '—';
  return <div className="diagnostics">
    <section className="panel diagnostics-panel" aria-label={t('Takte & Abtauung')}>
      <h2>{t('Takte & Abtauung')}</h2>
      <p>{t('Verdichterstarts und Abtauungen werden getrennt gezählt. Datenlücken erzeugen keine Starts.')}</p>
      <form className="diagnostics-range" onSubmit={event => {
        event.preventDefault();
        const start = Date.parse(from + 'Z'), end = Date.parse(to + 'Z');
        if (!Number.isFinite(start) || !Number.isFinite(end) || start < 0 || end <= start || end - start > 168 * hour) {
          setRangeError(true);
          return;
        }
        choose({ from: start, to: end });
      }}>
        <div className="diagnostics-links">
          <Button type="button" onClick={() => choose(recently(6))}>{t('Letzte 6 Stunden')}</Button>
          <Button type="button" onClick={() => choose(recently(24))}>{t('Letzte 24 Stunden')}</Button>
          <Button type="button" onClick={() => choose(recently(168))}>{t('Letzte 7 Tage')}</Button>
        </div>
        <div className="diagnostics-links">
          <label>{t('Von (UTC)')}<input type="datetime-local" step="1" value={from} required onChange={event => setFrom(event.target.value)} /></label>
          <label>{t('Bis (UTC)')}<input type="datetime-local" step="1" value={to} required onChange={event => setTo(event.target.value)} /></label>
          <Button type="submit">{t('Zeitraum anwenden')}</Button>
        </div>
      </form>
      {rangeError && <p role="alert" className="warning">{t('Wähle einen gültigen Zeitraum von höchstens 7 Tagen.')}</p>}
      {error && <p role="alert" className="warning">{t('Diagnosedaten konnten nicht geladen werden.')} <Button onClick={() => choose({ ...range })}>{t('Neu laden')}</Button></p>}
      {!error && !result && <p role="status">{t('Diagnosedaten werden geladen.')}</p>}
      {result && <>
        <p>{chartTime(range.from)} – {chartTime(range.to)}</p>
        {!compressorKnown && !defrostKnown && <p role="status">{t('Keine auswertbaren Diagnosedaten im Zeitraum.')}</p>}
        {(result.unknownCompressorSeconds > 0 || result.unknownDefrostSeconds > 0) && <p className="settings-help">
          {t('Unbekannte Dauer: Verdichter {0}, Abtausignal {1}.', [duration(result.unknownCompressorSeconds), duration(result.unknownDefrostSeconds)])}
        </p>}
        <dl className="diagnostics-metrics">
          <div><dt>{t('Beobachtete Verdichterstarts')}</dt><dd>{count(result.starts, compressorKnown)}</dd>
            {compressorKnown && <dd>{t('Heizen {0} · Warmwasser {1} · Abtauen {2} · Sonstige {3}', [result.heatingStarts, result.hotWaterStarts, result.defrostStarts, result.otherStarts])}</dd>}</div>
          <div><dt>{t('Beobachtete Verdichterlaufzeit')}</dt><dd>{duration(compressorKnown ? result.runSeconds : null)}</dd>
            {compressorKnown && <dd>{t('Heizen {0} · Warmwasser {1} · Abtauen {2} · Sonstige {3}', [result.heatingSeconds, result.hotWaterSeconds, result.defrostRunSeconds, result.otherRunSeconds].map(duration))}</dd>}</div>
          <div><dt>{t('Beobachtete Abtauungen')}</dt><dd>{count(result.defrosts, defrostKnown)}</dd>
            <dd>{t('Dauer des Abtausignals: {0}', [duration(defrostKnown ? result.defrostSeconds : null)])}</dd></div>
          <div><dt>{t('Vollständig beobachtete Läufe')}</dt><dd>{count(result.completeRuns, compressorKnown)}</dd>
            <dd>{t('Kürzeste beobachtete Pause: {0}', [duration(result.shortestPauseSeconds)])}</dd></div>
        </dl>
        <h3>{t('Zeitachse der Betriebsphasen')}</h3>
        <div className="diagnostics-timeline" aria-hidden="true">
          {result.timeline.map(phase => <span key={phase.from} data-phase={phase.phase}
            style={{ width: `${(phase.to - phase.from) * 100 / availableSeconds}%` }} />)}
        </div>
        {result.timelineTruncated && <p>{t('Die Zeitachse ist gekürzt. Die Kennzahlen gelten für den gesamten Zeitraum.')}</p>}
        <ol className="diagnostics-events" aria-label={t('Letzte 50 angezeigte Phasen')}>
          {result.timeline.slice(-50).reverse().map(phase => <li key={phase.from}>
            <span className="diagnostics-phase" data-phase={phase.phase}>{t(phaseLabels[phase.phase])}</span>
            <span>{chartTime(phase.from * 1000)} · {duration(phase.to - phase.from)}</span>
            <Button onClick={() => setDetail({ key: phase.phase === 'defrost' ? 'defrostState' : 'compressorFrequency',
              range: { from: Math.max(0, phase.from * 1000 - 120000), to: phase.to * 1000 + 120000 } })}>{t('Messwertverlauf öffnen')}</Button>
          </li>)}
        </ol>
      </>}
    </section>
    <WaermewachtCredits />
    {detail && <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}>
      <MetricChartDialog metricKey={detail.key} label={detail.key === 'defrostState' ? 'Abtauen' : 'Verdichterfrequenz'}
        initialRange={detail.range} fromPlantModel={false} onClose={() => setDetail(null)} />
    </Suspense>}
  </div>;
}
