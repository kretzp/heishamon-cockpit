import { lazy, Suspense, useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import type { TimeRange } from './charts/historyRange';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import { WaermewachtCredits } from './WaermewachtCredits';

const MetricChartDialog = lazy(() => import('./charts/MetricChartDialog'));
type Energy = { electricalKwh: number | null; thermalKwh: number | null; performanceFactor: number | null;
  validSeconds: number; runningElectricalKwh: number | null; auxiliaryElectricalKwh: number | null;
  defrostElectricalKwh: number | null; unmeasuredAuxiliarySeconds: number; derivedModeSeconds: number };
type Charge = { from: number; to: number; durationSeconds: number; knownSeconds: number;
  startObserved: boolean; endObserved: boolean; leftClipped: boolean; rightClipped: boolean; hasGap: boolean;
  status: 'complete' | 'partial' | 'open'; kind: 'normal' | 'sterilization' | 'unknown';
  sterilizationEvidence: 'reported' | 'notReported' | 'unknown'; heaterReported: boolean;
  startTemperatureC: number | null; endTemperatureC: number | null; maximumTemperatureC: number | null;
  temperatureRiseK: number | null; energy: Energy; sources: string[] };
type Result = { from: number; to: number; totalCharges: number; completeCharges: number; truncated: boolean;
  charges: Charge[]; thermalKwh: number | null; electricalKwh: number | null; performanceFactor: number | null;
  methodVersion: string; minimumElectricalKwh: number };
const hour = 3600000;
const recent = (hours: number) => { const to = Math.floor(Date.now() / 1000) * 1000; return { from: to - hours * hour, to }; };
const input = (ms: number) => new Date(ms).toISOString().slice(0, 19);
const number = (value: number | null) => value === null ? '—' : chartNumber(value);
const states = { complete: 'Ladung vollständig erfasst', partial: 'Ladung nur teilweise erfasst', open: 'Am Zeitraumende offen' } as const;
const kinds = { normal: 'Normale Warmwasserladung', sterilization: 'Sterilisation gemeldet', unknown: 'Ladungsart nicht eindeutig' } as const;

export function DhwDiary() {
  useLanguage();
  const [range, setRange] = useState(() => recent(168));
  const [from, setFrom] = useState(() => input(range.from));
  const [to, setTo] = useState(() => input(range.to));
  const [invalid, setInvalid] = useState(false);
  const [failed, setFailed] = useState(false);
  const [result, setResult] = useState<Result | null>(null);
  const [detail, setDetail] = useState<TimeRange | null>(null);
  function choose(next: TimeRange) {
    setInvalid(false); setFailed(false); setResult(null); setRange(next);
    setFrom(input(next.from)); setTo(input(next.to));
  }
  useEffect(() => {
    const request = new AbortController();
    const params = new URLSearchParams({ from: new Date(range.from).toISOString(), to: new Date(range.to).toISOString() });
    void sessionFetch('/api/v1/diagnostics/dhw?' + params, { signal: request.signal, cache: 'no-store' })
      .then(async response => {
        if (!response.ok) throw new Error();
        const data = await response.json() as Result;
        if (!request.signal.aborted) setResult(data);
      }).catch(() => { if (!request.signal.aborted) setFailed(true); });
    return () => request.abort();
  }, [range]);
  return <div className="diagnostics">
    <section className="panel diagnostics-panel" aria-label={t('Warmwasser-Ladetagebuch')}>
      <h2>{t('Warmwasser-Ladetagebuch')}</h2>
      <p>{t('Einzelne Ladungen mit Dauer, Temperaturanstieg, gemessener Energie und Arbeitszahl. Abtauung unterbricht eine laufende Ladung nicht.')}</p>
      <form className="diagnostics-range" onSubmit={event => {
        event.preventDefault();
        const start = Date.parse(from + 'Z'), end = Date.parse(to + 'Z');
        if (!Number.isFinite(start) || !Number.isFinite(end) || start < 0 || end <= start || end - start > 31 * 24 * hour) {
          setInvalid(true); return;
        }
        choose({ from: start, to: end });
      }}>
        <div className="diagnostics-links">
          <Button type="button" onClick={() => choose(recent(24))}>{t('Letzte 24 Stunden')}</Button>
          <Button type="button" onClick={() => choose(recent(168))}>{t('Letzte 7 Tage')}</Button>
          <Button type="button" onClick={() => choose(recent(720))}>{t('Letzte 30 Tage')}</Button>
        </div>
        <div className="diagnostics-links">
          <label>{t('Von (UTC)')}<input type="datetime-local" step="1" value={from} required onChange={event => setFrom(event.target.value)} /></label>
          <label>{t('Bis (UTC)')}<input type="datetime-local" step="1" value={to} required onChange={event => setTo(event.target.value)} /></label>
          <Button type="submit">{t('Zeitraum anwenden')}</Button>
        </div>
      </form>
      {invalid && <p role="alert" className="warning">{t('Wähle einen gültigen Zeitraum von höchstens 31 Tagen.')}</p>}
      {failed && <p role="alert" className="warning">{t('Diagnosedaten konnten nicht geladen werden.')} <Button onClick={() => choose({ ...range })}>{t('Neu laden')}</Button></p>}
      {!failed && !result && <p role="status">{t('Diagnosedaten werden geladen.')}</p>}
      {result && <>
        <p>{chartTime(result.from * 1000)} – {chartTime(result.to * 1000)}</p>
        <dl className="diagnostics-metrics">
          <div><dt>{t('Erkannte Ladungen')}</dt><dd>{chartNumber(result.totalCharges)}</dd></div>
          <div><dt>{t('Vollständig erfasste Ladungen')}</dt><dd>{chartNumber(result.completeCharges)}</dd></div>
          <div><dt>{t('Erfasste Wärmeenergie')}</dt><dd>{number(result.thermalKwh)} kWh</dd></div>
          <div><dt>{t('Zugehörige elektrische Energie')}</dt><dd>{number(result.electricalKwh)} kWh</dd></div>
          <div><dt>{t('Arbeitszahl der erfassten Ladungsanteile')}</dt><dd>{number(result.performanceFactor)}</dd></div>
        </dl>
        {result.completeCharges < result.totalCharges && <p className="warning">{t('Teilbilanz: Unvollständige Ladungen enthalten nur die erfassten Anteile. Fehlende Energie wird nicht ergänzt.')}</p>}
        {result.totalCharges === 0 && <p role="status">{t('Keine Warmwasserladungen im gewählten Zeitraum erkannt. Fehlende Daten beweisen nicht, dass keine Ladung stattgefunden hat.')}</p>}
        {result.truncated && <p>{t('Die letzten 100 Ladungen werden angezeigt. Die Summen berücksichtigen alle erkannten Ladungen im Zeitraum.')}</p>}
        <div className="dhw-charges">{result.charges.map((charge, index) => <article className="diagnostics-finding" key={charge.from} aria-label={t('Warmwasserladung {0}', [index + 1])}>
          <h3>{chartTime(charge.from * 1000)} – {chartTime(charge.to * 1000)}</h3>
          <p><strong>{t(states[charge.status])}</strong> · {t(kinds[charge.kind])}</p>
          {(!charge.startObserved || !charge.endObserved || charge.hasGap) && <p>{t('Beginn, Ende oder Zwischenabschnitte sind nicht vollständig beobachtet. Die angezeigte Dauer ist nur der sichtbare Zeitraumanteil.')}</p>}
          <dl className="dhw-charge-data">
            <div><dt>{t('Dauer im Zeitraum')}</dt><dd>{duration(charge.durationSeconds)}</dd></div>
            <div><dt>{t('Sicher zugeordnete Dauer')}</dt><dd>{duration(charge.knownSeconds)}</dd></div>
            <div><dt>{t('Starttemperatur')}</dt><dd>{number(charge.startTemperatureC)} °C</dd></div>
            <div><dt>{t('Endtemperatur')}</dt><dd>{number(charge.endTemperatureC)} °C</dd></div>
            <div><dt>{t('Höchste Speichertemperatur')}</dt><dd>{number(charge.maximumTemperatureC)} °C</dd></div>
            <div><dt>{t('Temperaturanstieg (Maximum minus Start)')}</dt><dd>{number(charge.temperatureRiseK)} K</dd></div>
            <div><dt>{t('Erfasste Wärmeenergie')}</dt><dd>{number(charge.energy.thermalKwh)} kWh</dd></div>
            <div><dt>{t('Laufstrom')}</dt><dd>{number(charge.energy.runningElectricalKwh)} kWh</dd></div>
            <div><dt>{t('Gemessener Heizstabstrom')}</dt><dd>{number(charge.energy.auxiliaryElectricalKwh)} kWh</dd></div>
            <div><dt>{t('Zugehörige elektrische Energie')}</dt><dd>{number(charge.energy.electricalKwh)} kWh</dd></div>
            <div><dt>{t('Davon während Abtauung')}</dt><dd>{number(charge.energy.defrostElectricalKwh)} kWh</dd></div>
            <div><dt>{t('Arbeitszahl (AZ)')}</dt><dd>{number(charge.energy.performanceFactor)}</dd></div>
          </dl>
          <p>{t('Gültige Energiezeit: {0} von {1}.', [duration(charge.energy.validSeconds), duration(charge.durationSeconds)])}</p>
          {charge.heaterReported && <p>{t('Heizstabsignal während der Ladung aktiv. Energie wird ausschließlich aus gemessener Leistung berechnet.')}</p>}
          {charge.energy.unmeasuredAuxiliarySeconds > 0 && <p className="warning">{t('Heizstabstrom ist teilweise nicht gemessen. Die Bilanz enthält nur aufgezeichnete Energie.')}</p>}
          {charge.sterilizationEvidence === 'unknown' && <p>{t('Sterilisationssignal nicht vollständig aufgezeichnet; Ladungsart bleibt unbekannt.')}</p>}
          {charge.energy.derivedModeSeconds > 0 && <p>{t('Davon mit abgeleiteter Betriebsart: {0}. In den Energien und Arbeitszahlen enthalten.', [duration(charge.energy.derivedModeSeconds)])}</p>}
          <details><summary>{t('Datenbasis & Methode')}</summary><p>{charge.sources.join(' · ') || '—'}</p></details>
          <Button onClick={() => setDetail({ from: charge.from * 1000, to: charge.to * 1000 })}>{t('Messwertverlauf öffnen')}</Button>
        </article>)}</div>
        <details>
          <summary>{t('Datenbasis & Methode')}</summary>
          <p>{t('Ladungen entstehen aus aktivem Warmwasserbetrieb, auch ohne zusätzlichen Verdichterstart. Stillstand beendet eine Ladung; Abtauung bleibt zugeordnet. Lange Lücken trennen unvollständige Ladungsanteile.')}</p>
          <p>{t('Ladungs-AZ = Wärme geteilt durch Lauf- und gemessenen Heizstabstrom, ohne Bereitschaft. Eine AZ erscheint ab {0} kWh zugehörigem Strom. Die Gesamt-AZ ist ein Quotient der Summen.', [number(result.minimumElectricalKwh)])}</p>
          <p>{t('Eine gemeldete Sterilisation ist kein Nachweis hygienischer Desinfektion. Eine hohe Speichertemperatur allein ersetzt das Sterilisationssignal nicht.')}</p>
          <p>{t('Regel: {0}, Methode {1}.', ['dhw-charges', result.methodVersion])}</p>
        </details>
      </>}
    </section>
    <WaermewachtCredits />
    {detail && <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}>
      <MetricChartDialog metricKey="dhwTemperature" label="Warmwassertemperatur" initialRange={detail} fromPlantModel={false} onClose={() => setDetail(null)} />
    </Suspense>}
  </div>;
}
