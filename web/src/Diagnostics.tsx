import { lazy, Suspense, useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import type { TimeRange } from './charts/historyRange';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import './diagnostics.css';
import { CycleFindings, type CycleDetails } from './CycleFindings';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { CycleRuntimeQuality } from './CycleRuntimeQuality';
import { DiagnosticEfficiency } from './DiagnosticEfficiency';
import { WaermewachtCredits } from './WaermewachtCredits';
import { DhwDiary } from './DhwDiary';
import { PlantCheck } from './PlantCheck';

const MetricChartDialog = lazy(() => import('./charts/MetricChartDialog'));
const hour = 3600000;
const phaseLabels = { heating: 'Heizen', hotWater: 'Warmwasser', defrost: 'Abtauen', off: 'Stillstand',
  outage: 'Systemausfall – Laufzeit unbekannt', cooling: 'Kühlen', unknown: 'Betriebsart unbekannt', gap: 'Datenlücke' } as const;
type Phase = { from: number; to: number; phase: keyof typeof phaseLabels; derived?: boolean; assignmentBasis?: string; originalPhase?: keyof typeof phaseLabels };
type Result = CycleDetails & {
  starts: number; heatingStarts: number; hotWaterStarts: number; defrostStarts: number; otherStarts: number;
  completeRuns: number; shortestPauseSeconds: number | null; defrosts: number;
  runSeconds: number; heatingSeconds: number; hotWaterSeconds: number; defrostRunSeconds: number; otherRunSeconds: number;
  defrostSeconds: number; unknownCompressorSeconds: number; unknownDefrostSeconds: number;
  derivedHeatingSeconds?: number; derivedHotWaterSeconds?: number; derivedCoolingSeconds?: number; derivedDefrostSeconds?: number;
  measuredRuntimeSeconds?: number; derivedRuntimeSeconds?: number; derivedOtherSeconds?: number;
  systemOutageSeconds?: number; estimatedRuntimeSeconds?: number; estimatedDefrostSeconds?: number;
  coolingStarts: number; coolingSeconds: number; unknownOperatingSeconds: number;
  timeline: Phase[]; timelineTruncated: boolean;
};
const recently = (hours: number) => {
  const to = Math.floor(Date.now() / 1000) * 1000;
  return { from: to - hours * hour, to };
};
const utcInput = (ms: number) => new Date(ms).toISOString().slice(0, 19);


export function DiagnosticsPanel() {
  useLanguage();
  const [view, setView] = useState<'cycles' | 'efficiency' | 'dhw' | 'check'>('cycles');
  return <div className="diagnostics">
    <div className="diagnostics-links" role="group" aria-label={t('Diagnoseansicht')}>
      <Button aria-pressed={view === 'check'} onClick={() => setView('check')}>{t('Anlagencheck')}</Button>
      <Button aria-pressed={view === 'cycles'} onClick={() => setView('cycles')}>{t('Takte & Abtauung')}</Button>
      <Button aria-pressed={view === 'efficiency'} onClick={() => setView('efficiency')}>{t('Effizienzanalyse')}</Button>
      <Button aria-pressed={view === 'dhw'} onClick={() => setView('dhw')}>{t('Warmwasser-Ladetagebuch')}</Button>
    </div>
    {view === 'cycles' ? <CyclesPanel /> : view === 'efficiency' ? <DiagnosticEfficiency /> : view === 'dhw' ? <DhwDiary /> : <PlantCheck />}
  </div>;
}

function CyclesPanel() {
  useLanguage();
  const [minimumRunMinutes, setMinimumRunMinutes] = useState(10);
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
    const params = new URLSearchParams({ from: new Date(range.from).toISOString(), to: new Date(range.to).toISOString(), minimumRunMinutes: String(minimumRunMinutes) });
    void sessionFetch('/api/v1/diagnostics/cycles?' + params, { signal: request.signal, cache: 'no-store' })
      .then(async response => {
        if (!response.ok) throw new Error();
        const data = await response.json() as Result;
        if (!request.signal.aborted) setResult(data);
      }).catch(() => { if (!request.signal.aborted) setError(true); });
    return () => request.abort();
  }, [range, minimumRunMinutes]);

  const availableSeconds = (range.to - range.from) / 1000;
  const compressorKnown = result !== null && result.unknownCompressorSeconds < availableSeconds;
  const defrostKnown = result !== null && result.unknownDefrostSeconds < availableSeconds;
  const count = (value: number, known: boolean) => known ? chartNumber(value) : '—';
  return <div className="diagnostics">
    <section className="panel diagnostics-panel" aria-label={t('Takte & Abtauung')}>
      <h2>{t('Takte & Abtauung')}</h2>
      <p className="settings-help">{t('Zeitdauern im Format hh:mm:ss; Stunden können größer als 24 sein.')}</p>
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
      <label className="diagnostics-threshold">{t('Grenze für kurze Verdichterläufe')}
        <select aria-describedby="cycle-threshold-help cycle-warning-help" value={minimumRunMinutes} onChange={event => {
          setResult(null);
          setError(false);
          setMinimumRunMinutes(Number(event.target.value));
        }}>
          {[1, 5, 10, 15, 20, 30, 60].map(minutes => <option key={minutes} value={minutes}>{minutes} min</option>)}
        </select>
      </label>
      <p id="cycle-threshold-help" className="settings-help">{t("Die Grenze gilt für alle Verdichterläufe: Heizen, Warmwasser, Kühlen, Abtauen und gemischte Läufe. Nur kürzere Läufe zählen als kurz; genau die gewählte Dauer zählt nicht dazu. Die Auswahl ändert Anzahl und Markierungen kurzer Läufe, keine Geräteeinstellung, Laufzeiten oder Arbeitszahlen. Läufe mit abtaubedingtem Start sind von dieser Bewertung ausgenommen.")}</p>
      <p id="cycle-warning-help" className="settings-help">{t("Unabhängig von dieser Auswahl warnt die Warnbewertung bei mehr als 3 Starts innerhalb einer Stunde oder mindestens 3 Läufen unter 6 Minuten innerhalb der letzten 24 Stunden. Abtaubedingte Starts und ihre Läufe sind davon ausgenommen.")}</p>
      {rangeError && <p role="alert" className="warning">{t('Wähle einen gültigen Zeitraum von höchstens 7 Tagen.')}</p>}
      {error && <p role="alert" className="warning">{t('Diagnosedaten konnten nicht geladen werden.')} <Button onClick={() => choose({ ...range })}>{t('Neu laden')}</Button></p>}
      {!error && !result && <p role="status">{t('Diagnosedaten werden geladen.')}</p>}
      {result && <>
        <p>{chartTime(range.from)} – {chartTime(range.to)}</p>
        {!compressorKnown && !defrostKnown && <p role="status">{t('Keine auswertbaren Diagnosedaten im Zeitraum.')}</p>}
        {(result.unknownCompressorSeconds > 0 || result.unknownDefrostSeconds > 0) && <p className="settings-help">
          {t('Unbekannte Dauer: Verdichter {0}, Abtausignal {1}.', [duration(result.unknownCompressorSeconds), duration(result.unknownDefrostSeconds)])}
        </p>}
        {result.unknownOperatingSeconds > 0 && <p className="settings-help">{t('Nicht zugeordnete Betriebsabschnitte: {0}.', [duration(result.unknownOperatingSeconds)])}</p>}
        <dl className="diagnostics-metrics">
          <div><dt>{t('Beobachtete Verdichterstarts')}</dt><dd>{count(result.starts, compressorKnown)}</dd>
            {compressorKnown && <dd>{t('Heizen {0} · Warmwasser {1} · Kühlen {2} · Abtauen {3} · Sonstige {4}', [result.heatingStarts, result.hotWaterStarts, result.coolingStarts ?? 0, result.defrostStarts, result.otherStarts])}</dd>}</div>
          <div><dt>{t('Abtaubedingte Verdichterstarts')}</dt><dd>{count(result.defrostStarts, compressorKnown)}</dd>
            <dd>{t('Für die Taktbewertung: {0} Starts ohne Abtauung.', [result.shortCycling.evaluatedStarts ?? result.starts - result.defrostStarts])}</dd></div>
          <div><dt>{t('Verdichterlaufzeit mit Lückentoleranz')}</dt><dd>{duration(compressorKnown ? result.runSeconds : null)}</dd>
            {compressorKnown && <dd>{t('Heizen {0} · Warmwasser {1} · Kühlen {2} · Abtauen {3} · Sonstige {4}', [result.heatingSeconds, result.hotWaterSeconds, result.coolingSeconds ?? 0, result.defrostRunSeconds, result.otherRunSeconds].map(duration))}</dd>}</div>
          <div><dt>{t('Beobachtete Abtauungen')}</dt><dd>{count(result.defrosts, defrostKnown)}</dd>
            <dd>{t('Dauer des Abtausignals: {0}', [duration(defrostKnown ? result.defrostSeconds : null)])}</dd></div>
          <div><dt>{t('Vollständig beobachtete Läufe')}</dt><dd>{count(result.completeRuns, compressorKnown)}</dd>
            <dd>{t('Kürzeste beobachtete Pause: {0}', [duration(result.shortestPauseSeconds)])}</dd></div>
        </dl>
        <CycleRuntimeQuality data={result} formatDuration={duration} />
        <CycleFindings details={result} onOpenRun={run => setDetail({ key: 'compressorFrequency',
          range: { from: Math.max(0, run.from * 1000 - 120000), to: run.to * 1000 + 120000 } })} />
        <h3>{t('Zeitachse der Betriebsphasen')}</h3>
        <p className="settings-help">{t("Unbekannte Abschnitte und Datenlücken bis einschließlich 5 Minuten werden zwischen gleichen Betriebsarten zugeordnet. Zwischen Abtauen und einer anderen Betriebsart gilt die andere Betriebsart. Abgeleitete Abschnitte sind in den Laufzeiten enthalten und separat ausgewiesen. Messlücken bleiben in der Datenqualität sichtbar.")}</p>
        <p className="settings-help">{t("Bei unklaren kurzen Abschnitten gilt zuerst ein eindeutiger gültiger Wärmekanal, sonst die nachfolgende Betriebsart. Das gilt gemeinsam für Laufzeiten und vorhandene Energiedaten. Bekannte Betriebsarten, Abtauübergänge und Systemausfälle werden dadurch nicht überschrieben.")}</p>
        <div className="diagnostics-timeline" aria-hidden="true">
          {result.timeline.map(phase => <span key={phase.from} data-phase={phase.phase} data-derived={phase.derived || undefined}
            style={{ width: `${(phase.to - phase.from) * 100 / availableSeconds}%` }} />)}
        </div>
        {result.timelineTruncated && <p>{t('Die Zeitachse ist gekürzt. Die Kennzahlen gelten für den gesamten Zeitraum.')}</p>}
        <ol className="diagnostics-events" aria-label={t('Letzte 50 angezeigte Phasen')}>
          {result.timeline.slice(-50).reverse().map(phase => <li key={phase.from}>
            <span className="diagnostics-phase" data-phase={phase.phase}>{t(phaseLabels[phase.phase])}</span>
            {phase.derived && <span>{t(phase.assignmentBasis === 'recordedDefrost' ? 'Abgeleitete Verdichterlaufzeit bei gemeldetem Abtauen' : phase.assignmentBasis === 'heatChannel' ? 'Abgeleitet aus eindeutigem Wärmekanal' : phase.assignmentBasis === 'sameMode' ? 'Abgeleitet: gleiche Betriebsart davor und danach' : phase.assignmentBasis === 'followingMode' ? 'Abgeleitet: nachfolgende Betriebsart' : phase.assignmentBasis === 'defrostTransition' ? 'Abgeleitet: andere Betriebsart neben Abtauen' : 'Abgeleitet aus benachbarten Betriebsphasen')} · {t(phaseLabels[phase.originalPhase ?? 'unknown'])}</span>}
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
