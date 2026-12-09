import { SourcePages, useSourcePage } from './SourcePages';
import { SourceProvenance } from './SourceProvenance';
import type { EfficiencyProvenance } from './outdoorTypes';
import { useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import { OutdoorEfficiency } from './OutdoorEfficiency';
import { WaermewachtCredits } from './WaermewachtCredits';

type Mode = {
  mode: 'heat' | 'dhw' | 'combined'; electricalKwh: number | null; thermalKwh: number | null; performanceFactor: number | null;
  validSeconds: number; observedSeconds: number; status: 'noData' | 'partial' | 'available' | 'mixedSources' | 'insufficientEnergy';
  runningElectricalKwh: number | null; standbyElectricalKwh: number | null; auxiliaryElectricalKwh: number | null;
  defrostElectricalKwh: number | null; unmeasuredAuxiliarySeconds: number; multipleSources: boolean; derivedModeSeconds?: number;
};
type Result = {
  from: number; to: number; expectedSeconds: number; validSeconds: number; methodVersion: string;
  minimumElectricalKwh: number; combined: Mode; analysisComplete?: boolean;
  modes: Mode[];
  sources: { electricalSource: string; generation: string; from: number; to: number; modes: Mode[]; provenance?: EfficiencyProvenance | null }[];
  exclusions: { reason: keyof typeof reasons; seconds: number }[];
};
export const diagnosticEnergyReasons = {
  dataGap: 'Fehlende oder nicht benachbarte Messwerte', restart: 'Neustart der Aufzeichnung',
  modeChange: 'Wechsel der Betriebsart', sourceChange: 'Wechsel der Stromquelle oder Konfiguration',
  invalidSource: 'Stromquelle nicht verlässlich aufgezeichnet', invalidPower: 'Leistungsdaten fehlen oder sind nicht verwendbar',
  heaterBoundary: 'Externe Heizstableistung fehlt oder ist nicht null',
  defrost: 'Abtauung', heater: 'Heizstabeinsatz', standby: 'Stillstand', cooling: 'Kühlbetrieb',
  unknown: 'Betriebsart unbekannt', sourceLimit: 'Zu viele Quellenwechsel: Zeitraum verkürzen',
} as const;
const reasons = diagnosticEnergyReasons;
const statusLabels = { noData: 'Nicht beurteilbar', partial: 'Nur eingeschränkt beurteilbar',
  available: 'Für die erfassten Betriebsintervalle berechnet', mixedSources: 'Getrennte Quellen: siehe Einzelwerte',
  insufficientEnergy: 'Noch keine belastbare Arbeitszahl' } as const;
const hour = 3600000;
const recent = (hours: number) => {
  const to = Math.floor(Date.now() / 1000) * 1000;
  return { from: to - hours * hour, to };
};
const input = (ms: number) => new Date(ms).toISOString().slice(0, 19);
const number = (value: number | null) => value === null ? '—' : chartNumber(value);
const modeName = (mode: Mode['mode']) => mode === 'combined' ? t('Gesamtbilanz mit Bereitschaft') : mode === 'heat' ? t('Heizen') : t('Warmwasser');

type PeriodCoverage = { validSeconds: number; expectedSeconds: number };
const coverage = (valid: number, expected: number) => expected > 0
  ? chartNumber(Math.floor(valid * 1000 / expected) / 10) : '—';

function ModeCard({ mode, period, labelPrefix }: { mode: Mode; period: PeriodCoverage; labelPrefix?: string }) {
  return <section className="diagnostics-efficiency-card" aria-label={labelPrefix ? labelPrefix + ' · ' + modeName(mode.mode) : modeName(mode.mode)}>
    <h3>{modeName(mode.mode)}</h3>
    <p>{t(statusLabels[mode.status])}</p>
    <dl>
      <div><dt>{t('Arbeitszahl (AZ)')}</dt><dd className="diagnostics-az">{number(mode.performanceFactor)}</dd></div>
      <div className="diagnostics-coverage">
        <dt>{t('Datenbasis der Arbeitszahl')}</dt>
        <dd>{t('Auswertbare Zeit im gewählten Zeitraum: {0} %.', [coverage(period.validSeconds, period.expectedSeconds)])}</dd>
        <dd>{t('Gültige Energiepaare im zugeordneten Betrieb: {0} %.', [coverage(mode.validSeconds, mode.observedSeconds)])}</dd>
        <dd><strong>{t(period.validSeconds === 0 || mode.validSeconds === 0 ? 'Keine auswertbaren Energiedaten'
          : period.validSeconds < period.expectedSeconds || mode.validSeconds < mode.observedSeconds || mode.status === 'partial' || mode.unmeasuredAuxiliarySeconds > 0 ? 'Teilbilanz – keine vollständige Zeitraumbilanz'
            : 'Gewählter Zeitraum vollständig erfasst')}</strong></dd>
      </div>
      <div><dt>{t('Erfasste Wärmeenergie')}</dt><dd>{number(mode.thermalKwh)} kWh</dd></div>
      <div><dt>{t('Zugehörige elektrische Energie')}</dt><dd>{number(mode.electricalKwh)} kWh</dd></div>
      <div><dt>{t('Laufstrom')}</dt><dd>{number(mode.runningElectricalKwh)} kWh</dd></div>
      <div><dt>{t('Bereitschaftsstrom')}</dt><dd>{number(mode.standbyElectricalKwh)} kWh</dd></div>
      <div><dt>{t('Gemessener Heizstabstrom')}</dt><dd>{number(mode.auxiliaryElectricalKwh)} kWh</dd></div>
      <div><dt>{t('Davon während Abtauung')}</dt><dd>{number(mode.defrostElectricalKwh)} kWh</dd></div>
    </dl>
    {mode.unmeasuredAuxiliarySeconds > 0 && <p className="warning">{t('Heizstabstrom ist teilweise nicht gemessen. Die Bilanz enthält nur aufgezeichnete Energie.')}</p>}
    {(mode.derivedModeSeconds ?? 0) > 0 && <p className="settings-help">{t("Davon mit abgeleiteter Betriebsart: {0}. In den Energien und Arbeitszahlen enthalten.", [duration(mode.derivedModeSeconds!)])}</p>}
    {mode.multipleSources && <p className="settings-help">{t('Energien verschiedener Messkonfigurationen werden als Kontrollsumme gezeigt. Arbeitszahlen bleiben je belegter Konfiguration getrennt.')}</p>}
    <p>{t('Zeit mit gültigen Energiepaaren: {0} von {1} zugeordnetem Betrieb.',
      [duration(mode.validSeconds), duration(mode.observedSeconds)])}</p>
  </section>;
}

export function DiagnosticEfficiency() {
  useLanguage();
  const [view, setView] = useState<'balance' | 'outdoor'>('balance');
  return <div className="diagnostics"><div className="diagnostics-links" role="group" aria-label={t('Effizienzansicht')}>
    <Button aria-pressed={view === 'balance'} onClick={() => setView('balance')}>{t('Zeitraumbilanz')}</Button>
    <Button aria-pressed={view === 'outdoor'} onClick={() => setView('outdoor')}>{t('Außentemperaturvergleich')}</Button>
  </div>{view === 'balance' ? <PeriodEfficiency /> : <OutdoorEfficiency />}</div>;
}
const emptySources: Result['sources'] = [];
function PeriodEfficiency() {
  useLanguage();
  const [range, setRange] = useState(() => recent(24));
  const [from, setFrom] = useState(() => input(range.from));
  const [to, setTo] = useState(() => input(range.to));
  const [invalid, setInvalid] = useState(false);
  const [failed, setFailed] = useState(false);
  const [result, setResult] = useState<Result | null>(null);
  const pages = useSourcePage(result?.sources ?? emptySources);
  function choose(next: typeof range) {
    setInvalid(false); setFailed(false); setResult(null); setRange(next);
    setFrom(input(next.from)); setTo(input(next.to));
  }
  useEffect(() => {
    const request = new AbortController();
    const params = new URLSearchParams({ from: new Date(range.from).toISOString(), to: new Date(range.to).toISOString() });
    void sessionFetch('/api/v1/diagnostics/efficiency?' + params, { signal: request.signal, cache: 'no-store' })
      .then(async response => {
        if (!response.ok) throw new Error();
        const data = await response.json() as Result;
        if (!request.signal.aborted) setResult(data);
      }).catch(() => { if (!request.signal.aborted) setFailed(true); });
    return () => request.abort();
  }, [range]);
  return <div className="diagnostics">
    <section className="panel diagnostics-panel" aria-label={t('Effizienzanalyse')}>
      <h2>{t('Effizienzanalyse')}</h2>
      <p className="settings-help">{t('Zeitdauern im Format hh:mm:ss; Stunden können größer als 24 sein.')}</p>
      <p>{t('Getrennte Arbeitszahlen für Heizen und Warmwasser: Summe der Wärmeenergie geteilt durch die zugehörige elektrische Energie.')}</p>
      <form className="diagnostics-range" onSubmit={event => {
        event.preventDefault();
        const start = Date.parse(from + 'Z'), end = Date.parse(to + 'Z');
        if (!Number.isFinite(start) || !Number.isFinite(end) || start < 0 || end <= start || end - start > 31 * 24 * hour) {
          setInvalid(true); return;
        }
        choose({ from: start, to: end });
      }}>
        <div className="diagnostics-links">
          <Button type="button" onClick={() => choose(recent(6))}>{t('Letzte 6 Stunden')}</Button>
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
        {result.analysisComplete && <p>{t('Alle vorhandenen Messdaten verarbeitet. Fehlende Messwerte bleiben ausgeschlossen.')}</p>}
        <p>{chartTime(result.from * 1000)} – {chartTime(result.to * 1000)}</p>
        <div className="diagnostics-efficiency-grid">{result.modes.map(mode => <ModeCard key={mode.mode} mode={mode} period={result} />)}</div>
        {result.combined && <ModeCard mode={result.combined} period={result} />}
        {result.sources.length > 0 && <section aria-label={t('Arbeitszahlen je Messkonfiguration')}>
          <h3>{t('Arbeitszahlen je Messkonfiguration')}</h3>
          {(result.modes.some(mode => mode.multipleSources) || result.combined?.multipleSources) && <p className="diagnostics-source-explanation">
            {t('Keine gemeinsame AZ: Im Zeitraum wurden unterschiedliche Messkonfigurationen verwendet. Ob ihre Strommessungen dieselben Verbraucher erfassen, ist nicht für alle belegt. Eine gemeinsame Arbeitszahl könnte deshalb irreführend sein. Die Energiesummen oben bleiben als Kontrollsumme sichtbar.')}
          </p>}
          <SourcePages page={pages.page} total={result.sources.length} onChange={pages.setPage} />
          {pages.visible.map((group, index) => {
            const label = t('Messkonfiguration {0}', [pages.offset + index + 1]);
            const name = group.provenance ? t('Historischer Shelly-Messpfad · C/A') : group.electricalSource === 'heishamon-extra' ? 'HeishaMon Extra' : t('Externer Wärmepumpen-Stromzähler');
            return <section key={group.electricalSource + ':' + group.generation} className="diagnostics-source" aria-label={label}>
              <h4>{label} · {name}</h4>
              <p>{chartTime(group.from * 1000)} – {chartTime(group.to * 1000)}</p>
              <div className="diagnostics-efficiency-grid">{group.modes.map(mode => <section key={mode.mode} className="diagnostics-efficiency-card" aria-label={label + ' · ' + modeName(mode.mode)}>
                <h4>{modeName(mode.mode)}</h4>
                <dl><div><dt>{t('Arbeitszahl (AZ)')}</dt><dd className="diagnostics-az">{number(mode.performanceFactor)}</dd></div></dl>
                <p>{t(statusLabels[mode.status])}</p>
                {mode.performanceFactor === null && mode.status === 'insufficientEnergy' && <p>{t('Eine AZ erscheint ab {0} kWh zugehörigem Strom und positiver Wärmeenergie. Gemessene Energien bleiben darunter sichtbar.', [chartNumber(result.minimumElectricalKwh)])}</p>}
                <p>{t('Zeit mit gültigen Energiepaaren: {0} von {1} zugeordnetem Betrieb.', [duration(mode.validSeconds), duration(mode.observedSeconds)])}</p>
              </section>)}</div>
              <details><summary>{t('Energiedetails dieser Messkonfiguration')}</summary>
                <SourceProvenance value={group.provenance} />
                <div className="diagnostics-efficiency-grid">{group.modes.map(mode => <ModeCard key={mode.mode} mode={mode} period={result} labelPrefix={label + ' · ' + t('Energiedetails dieser Messkonfiguration')} />)}</div>
                <details><summary>{t('Technische Details')}</summary><p>{group.electricalSource}:{group.generation}</p></details>
              </details>
            </section>;
          })}
        </section>}
        <p>{t('Zeit mit gültigen Energiepaaren: {0} von {1} im gewählten Zeitraum.',
          [duration(result.validSeconds), duration(result.expectedSeconds)])}</p>
        <p className="settings-help">{t('Wie Wärmewacht: AZ je Betriebsart mit Lauf- und Heizstabstrom, ohne Bereitschaft. Die Gesamtbilanz enthält zusätzlich Bereitschaftsstrom. Abtauung gehört zur vorherigen Betriebsart. Kühlung bleibt getrennt.')}</p>
        <p className="settings-help">{t('Bereitschaftsstrom aller Betriebsarten zählt zur Gesamtbilanz; Kühllaufstrom und Kühlwärme nicht.')}</p>
        <p className="settings-help">{t("Betriebsarten werden wie bei Takte & Abtauung zugeordnet: unbekannte Abschnitte bis 5 Minuten zwischen gleichen Betriebsarten; neben Abtauen gilt die andere Betriebsart. Nur vorhandene gültige Leistungsdaten gehen in Energie und AZ ein. Fehlende Energie wird nicht ergänzt.")}</p>
        <p className="settings-help">{t("Bei unklaren kurzen Abschnitten gilt zuerst ein eindeutiger gültiger Wärmekanal, sonst die nachfolgende Betriebsart. Das gilt gemeinsam für Laufzeiten und vorhandene Energiedaten. Bekannte Betriebsarten, Abtauübergänge und Systemausfälle werden dadurch nicht überschrieben.")}</p>
        <details>
          <summary>{t('Technische Details')}</summary>
          <p>{t('Es zählt die aufgezeichnete Messqualität. Keine zusätzliche 200-W-, 120-s- oder 60-s-COP-Grenze. Datenlücken und unbekannte Energie werden nicht aufgefüllt.')}</p>
          <p>{t('Eine AZ erscheint ab {0} kWh zugehörigem Strom und positiver Wärmeenergie. Gemessene Energien bleiben darunter sichtbar.', [chartNumber(result.minimumElectricalKwh)])}</p>
          <p>{t('Wärme stammt aus HeishaMon Extra; Heizstabwärme und negative Abtauwärme werden nicht hinzugeschätzt. Stromzähler müssen getrennte, passende Messgrenzen haben.')}</p>
          <p>{t('Methode: {0}.', [result.methodVersion])}</p>
          <dl className="diagnostics-exclusions">{result.exclusions.map(row => <div key={row.reason}>
            <dt>{t(reasons[row.reason])}</dt><dd>{duration(row.seconds)}</dd>
          </div>)}</dl>
        </details>
      </>}
    </section>
    <WaermewachtCredits />
  </div>;
}
