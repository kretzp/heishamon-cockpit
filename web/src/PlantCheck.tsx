import { lazy, Suspense, useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import type { TimeRange } from './charts/historyRange';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import { WaermewachtCredits } from './WaermewachtCredits';
import type { CycleDetails } from './CycleFindings';
import { diagnosticEnergyReasons } from './DiagnosticEfficiency';
import { HeaterChecks } from './HeaterChecks';
import { plantCheckVerdict } from './plantCheckVerdict';

const MetricChartDialog = lazy(() => import('./charts/MetricChartDialog'));
export type Finding = { ruleId: string; methodVersion: string; status: 'attention' | 'partial' | 'notAssessable' | 'observed' | 'normal';
  reasonCode: string; from: number; to: number; coveredSeconds: number; expectedSeconds: number; metricKey: string };
export type Result = { from: number; to: number; methodVersion: string; findings: Finding[]; cycling: CycleDetails['shortCycling'];
  operation?: { longestRunningSeconds: number; regularStops: number; unknownSeconds: number; minimumSeconds: number; sustainedOperation: boolean; methodVersion: string };
  runtime: { systemOutageSeconds: number; derivedRuntimeSeconds: number; unknownOperatingSeconds: number; unknownCompressorSeconds: number };
  energy: { validSeconds: number; sources: { electricalSource: string; generation: string }[];
    exclusions: { reason: keyof typeof diagnosticEnergyReasons; seconds: number }[];
    combined: { unmeasuredAuxiliarySeconds: number; auxiliaryElectricalKwh: number | null; derivedModeSeconds: number } };
  heater: { activeSeconds: number; coveredSeconds: number; unknownSeconds: number; defrostSeconds: number;
    heatingSeconds: number; hotWaterSeconds: number; unclassifiedActiveSeconds: number; firstActive: number | null; lastActive: number | null } };
const titles: Record<string, string> = { 'compressor-short-runs': 'Taktverhalten', 'recorded-runtime-coverage': 'Betriebsdaten & Systemausfälle',
  'recorded-energy-coverage': 'Vollständigkeit der Energiebilanz', 'recorded-heater-use': 'Gemeldeter Heizstabeinsatz' };
const tones = { positive: { label: 'Positiv', symbol: '✓' }, negative: { label: 'Negativ', symbol: '⚠' }, neutral: { label: 'Neutral', symbol: 'ⓘ' } } as const;
const recent = (hours: number) => { const to = Math.floor(Date.now() / 1000) * 1000; return { from: to - hours * 3600000, to }; };
const input = (ms: number) => new Date(ms).toISOString().slice(0, 19);

export function PlantCheck() {
  useLanguage();
  const [range, setRange] = useState(() => recent(24));
  const [from, setFrom] = useState(() => input(range.from));
  const [to, setTo] = useState(() => input(range.to));
  const [invalid, setInvalid] = useState(false);
  const [failed, setFailed] = useState(false);
  const [result, setResult] = useState<Result | null>(null);
  const [detail, setDetail] = useState<(Finding & { label?: string }) | null>(null);
  function choose(next: TimeRange) {
    setInvalid(false); setFailed(false); setResult(null); setRange(next);
    setFrom(input(next.from)); setTo(input(next.to));
  }
  useEffect(() => {
    const request = new AbortController();
    const params = new URLSearchParams({ from: new Date(range.from).toISOString(), to: new Date(range.to).toISOString() });
    void sessionFetch('/api/v1/diagnostics/findings?' + params, { signal: request.signal, cache: 'no-store' })
      .then(async response => { if (!response.ok) throw new Error(); const data = await response.json() as Result;
        if (!request.signal.aborted) setResult(data); })
      .catch(() => { if (!request.signal.aborted) setFailed(true); });
    return () => request.abort();
  }, [range]);
  return <div className="diagnostics">
    <section className="panel diagnostics-panel" aria-label={t('Anlagencheck')}>
      <h2>{t('Anlagencheck')}</h2>
      <p>{t('Hinweise aus aufgezeichneten Messwerten, nach Bedeutung sortiert. Jede Prüfung gilt nur für ihre Datenbasis; es gibt keine Gesamtnote für die Anlage.')}</p>
      <form className="diagnostics-range" onSubmit={event => {
        event.preventDefault(); const start = Date.parse(from + 'Z'), end = Date.parse(to + 'Z');
        if (!Number.isFinite(start) || !Number.isFinite(end) || start < 0 || end <= start || end - start > 7 * 86400000) { setInvalid(true); return; }
        choose({ from: start, to: end });
      }}>
        <div className="diagnostics-links">
          <Button type="button" onClick={() => choose(recent(24))}>{t('Letzte 24 Stunden')}</Button>
          <Button type="button" onClick={() => choose(recent(168))}>{t('Letzte 7 Tage')}</Button>
        </div>
        <div className="diagnostics-links">
          <label>{t('Von (UTC)')}<input type="datetime-local" step="1" value={from} required onChange={event => setFrom(event.target.value)} /></label>
          <label>{t('Bis (UTC)')}<input type="datetime-local" step="1" value={to} required onChange={event => setTo(event.target.value)} /></label>
          <Button type="submit">{t('Zeitraum anwenden')}</Button>
        </div>
      </form>
      {invalid && <p role="alert" className="warning">{t('Wähle einen gültigen Zeitraum von höchstens 7 Tagen.')}</p>}
      {failed && <p role="alert" className="warning">{t('Diagnosedaten konnten nicht geladen werden.')} <Button onClick={() => choose({ ...range })}>{t('Neu laden')}</Button></p>}
      {!failed && !result && <p role="status">{t('Diagnosedaten werden geladen.')}</p>}
      {result && <>
        <p>{t('Gewählter Zeitraum')}: {chartTime(result.from * 1000)} – {chartTime(result.to * 1000)}</p>
        <div className="plant-check-findings">{result.findings.map(finding => {
          const verdict = plantCheckVerdict(finding, result);
          return <article key={finding.ruleId} className="diagnostics-finding" data-status={finding.status} data-tone={verdict.tone} aria-label={t(titles[finding.ruleId])}>
          <h3 className="plant-check-category">{t(titles[finding.ruleId])}</h3>
          <span className="plant-check-tone"><span aria-hidden="true">{tones[verdict.tone].symbol}</span> {t(tones[verdict.tone].label)}</span>
          <h4 className="plant-check-verdict">{verdict.title}{verdict.limitation && <> <span className="plant-check-limitation">({verdict.limitation})</span></>}</h4>
          {finding.ruleId === 'compressor-short-runs' && <>
            {finding.reasonCode === 'observedLongRuns' && result.operation?.sustainedOperation
              ? <p>{t('Langer Verdichterlauf nachgewiesen: {0} aufgezeichnete Laufzeit, Abtauunterbrechungen ausgenommen. Mindestnachweis: {1}.', [duration(result.operation.longestRunningSeconds), duration(result.operation.minimumSeconds)])}</p>
              : result.cycling.eligibleRuns > 0 ? <p>{t('{0} von {1} bewertbaren abgeschlossenen Verdichterläufen waren kürzer als {2} Minuten.', [result.cycling.shortRuns, result.cycling.eligibleRuns, result.cycling.minimumRunSeconds / 60])}</p>
              : <p>{t('Es gibt keine sicher bewertbaren abgeschlossenen Verdichterläufe ohne abtaubedingten Start.')}</p>}
            {result.operation && <p>{t('Reguläre Stopps im gewählten Zeitraum: {0}. Einzelne Stopps heben einen belegten langen Lauf ohne Kurzläufe nicht auf.', [result.operation.regularStops])}</p>}
            <p>{t('Warnprüfung der letzten 24 Stunden ohne Abtaustarts: {0} kritisch kurze Läufe, maximal {1} Starts innerhalb einer Stunde.', [result.cycling.assessmentCriticalRuns ?? 0, result.cycling.maxStartsPerHour ?? 0])}</p>
            <p>{t('Warnschwellen: mehr als 3 Starts pro Stunde oder mindestens 3 kritisch kurze Läufe in 24 Stunden. Abtaubedingte Starts und ihre Läufe sind ausgeschlossen. Ein kurzer Lauf allein ist noch kein Warnbefund.')}</p>
            <p>{t('Abgeschlossene Läufe mit abtaubedingtem Start: {0}. Von der Kurztaktbewertung ausgenommen.', [result.cycling.excludedDefrostRuns ?? 0])}</p>
            <p>{t('Warnzeitraum')}: {chartTime((result.cycling.assessmentFrom ?? finding.from) * 1000)} – {chartTime((result.cycling.assessmentTo ?? finding.to) * 1000)}</p>
            {result.operation && <p className="settings-help">{t('Nur gültige aufgezeichnete Verdichter- und Abtauzustände zählen. Abtauzeit verlängert den Nachweis nicht. Fehlende Zustände, Messlücken und reguläre Stopps trennen die Läufe; bereits belegte lange Laufzeiten bleiben erhalten. Reguläre Kurzläufe und Warnungen haben Vorrang.')}</p>}
            {result.cycling.shortRuns > 0 && <p>{t('Vergleiche die kurzen Läufe im Messwertverlauf mit Außentemperatur, Vorlauf/Solltemperatur und Volumenstrom. Wiederkehrende kurze Läufe sind ein Anlass zur Prüfung, keine bestätigte Störung.')}</p>}
          </>}
          {finding.ruleId === 'recorded-runtime-coverage' && <>
            <dl className="diagnostics-metrics">
              <div><dt>{t('Systemausfall – Laufzeit unbekannt')}</dt><dd>{duration(result.runtime.systemOutageSeconds)}</dd></div>
              <div><dt>{t('Abgeleitete Verdichterlaufzeit')}</dt><dd>{duration(result.runtime.derivedRuntimeSeconds)}</dd></div>
              <div><dt>{t('Verdichterzustand unbekannt')}</dt><dd>{duration(result.runtime.unknownCompressorSeconds)}</dd></div>
              <div><dt>{t('Betriebsart unbekannt')}</dt><dd>{duration(result.runtime.unknownOperatingSeconds)}</dd></div>
            </dl>
            <p>{t('Unbekannte Zeiten können sich überschneiden und werden hier nicht addiert. Systemausfälle über 5 Minuten bleiben aus den Laufzeitsummen ausgeschlossen.')}</p>
            {finding.status !== 'normal' && <p>{t('Prüfe Aufzeichnungsstatus und Verbindung im betroffenen Zeitraum. Abgeleitete Betriebsarten ersetzen keine gemessenen Verdichterzustände.')}</p>}
          </>}
          {finding.ruleId === 'recorded-energy-coverage' && <>
            <p>{t('Nicht bilanzierte Zeit: {0}. Unbekannte Heizstabenergiezeit: {1}.', [duration(finding.expectedSeconds - finding.coveredSeconds), duration(result.energy.combined.unmeasuredAuxiliarySeconds)])}</p>
            <dl className="diagnostics-exclusions">{result.energy.exclusions.map(exclusion => <div key={exclusion.reason}>
              <dt>{t(diagnosticEnergyReasons[exclusion.reason] ?? 'Nicht zugeordneter Ausschlussgrund')}</dt><dd>{duration(exclusion.seconds)}</dd>
            </div>)}</dl>
            <p>{t('Heiz- und Warmwasserbilanz: Aktiver Kühlbetrieb liegt außerhalb dieser Bilanz und ist für sich keine Datenlücke.')}</p>
            {result.energy.combined.derivedModeSeconds > 0 && <p>{t('Davon mit abgeleiteter Betriebsart: {0}. In den Energien und Arbeitszahlen enthalten.', [duration(result.energy.combined.derivedModeSeconds)])}</p>}
            <p>{t('Betriebsdatenabdeckung und Energiepaarabdeckung sind unterschiedliche Größen. Fehlende Energie wird nicht ergänzt; eine niedrige Arbeitszahl allein ist kein Störungsbefund.')}</p>
            {(result.energy.exclusions.some(exclusion => exclusion.reason !== 'cooling') || result.energy.combined.unmeasuredAuxiliarySeconds > 0) &&
              <p>{t('Prüfe bei Lücken die zugehörigen Leistungsmesswerte und ihre Datenquelle. Quellenwechsel bleiben getrennt nachvollziehbar.')}</p>}
            <p>{t('Elektrische Quelle')}: {[...new Set(result.energy.sources.map(source => source.electricalSource === 'alternative-mqtt'
              ? t('Externer Wärmepumpen-Stromzähler') : source.electricalSource === 'heishamon-extra' ? 'HeishaMon Extra' : t('Nicht eindeutig zugeordnet')))].join(' · ') || '—'}</p>
          </>}
          {finding.ruleId === 'recorded-heater-use' && <>
            <dl className="diagnostics-metrics">
              <div><dt>{t('Heizstabsignal aktiv')}</dt><dd>{duration(result.heater.activeSeconds)}</dd></div>
              <div><dt>{t('Davon während Abtauung')}</dt><dd>{duration(result.heater.defrostSeconds)}</dd></div>
              <div><dt>{t('Heizen')}</dt><dd>{duration(result.heater.heatingSeconds)}</dd></div>
              <div><dt>{t('Warmwasser')}</dt><dd>{duration(result.heater.hotWaterSeconds)}</dd></div>
              <div><dt>{t('Kontext nicht zugeordnet')}</dt><dd>{duration(result.heater.unclassifiedActiveSeconds)}</dd></div>
              <div><dt>{t('Heizstabsignal unbekannt')}</dt><dd>{duration(result.heater.unknownSeconds)}</dd></div>
              <div><dt>{t('Gemessene Energie des Zusatzkanals')}</dt><dd>{result.energy.combined.auxiliaryElectricalKwh === null ? '—' : chartNumber(result.energy.combined.auxiliaryElectricalKwh)} kWh</dd></div>
            </dl>
            <p>{t('Gemeldete Einschaltzeit und gemessene Energie sind getrennte Belege. Ein positiver Zusatzkanal allein beweist keinen eingeschalteten Heizstab; ein aktives Signal ist kein Fehlernachweis.')}</p>
            {result.heater.firstActive !== null && <p>{t('Beobachteter Aktivitätsrahmen')}: {chartTime(result.heater.firstActive * 1000)} – {chartTime(result.heater.lastActive! * 1000)}</p>}
          </>}
          <p>{t('Abdeckung im gewählten Zeitraum: {0} von {1} ({2} %).', [duration(finding.coveredSeconds), duration(finding.expectedSeconds), chartNumber(Math.floor(finding.coveredSeconds * 1000 / finding.expectedSeconds) / 10)])}</p>
          {finding.status === 'notAssessable' && <p>{t('Fehlende Belege erlauben keine Entwarnung.')}</p>}
          <details className="diagnostics-technical"><summary>{t('Technische Details')}</summary>
            <p>{t('Regel: {0}, Methode {1}.', [finding.ruleId, finding.methodVersion])} · {finding.reasonCode}</p>
            {finding.ruleId === 'compressor-short-runs' && result.operation && <p>{result.operation.methodVersion}</p>}
            {finding.ruleId === 'recorded-energy-coverage' && <>
              <p>{result.energy.sources.map(source => `${source.electricalSource}:${source.generation}`).join(' · ') || '—'}</p>
              <p>{result.energy.exclusions.map(exclusion => exclusion.reason).join(' · ')}</p>
            </>}
          </details>
          {finding.ruleId === 'recorded-energy-coverage' ? <div className="diagnostics-links">
            {[
              ['heatPowerProduction', 'Heizen'], ['dhwPowerProduction', 'Warmwasser'],
              ...(result.energy.sources.some(source => source.electricalSource === 'alternative-mqtt')
                ? [['alternativeHeatpumpPower', 'Elektrische Quelle'], ['alternativeHeaterPower', 'Gemessene Energie des Zusatzkanals']] : []),
              ...(result.energy.sources.length === 0 || result.energy.sources.some(source => source.electricalSource === 'heishamon-extra')
                ? [['heatPowerConsumption', 'Heizstrom'], ['dhwPowerConsumption', 'Warmwasserstrom']] : []),
            ].map(([metricKey, label]) => <Button key={metricKey} onClick={() => setDetail({ ...finding, metricKey, label })}>{t('Messwertverlauf öffnen')} · {t(label)}</Button>)}
          </div> : <Button onClick={() => setDetail(finding)}>{t('Messwertverlauf öffnen')}</Button>}
        </article>; })}</div><HeaterChecks until={result.to} onOpen={(from, to, metricKey, label) => setDetail({ ...result.findings[3], from, to, metricKey, label })} />
      </>}
    </section>
    <WaermewachtCredits />
    {detail && <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}>
      <MetricChartDialog metricKey={detail.metricKey} label={detail.label ?? titles[detail.ruleId]} initialRange={{ from: Math.max(0, detail.from * 1000), to: detail.to * 1000 }} fromPlantModel={false} onClose={() => setDetail(null)} />
    </Suspense>}
  </div>;
}
