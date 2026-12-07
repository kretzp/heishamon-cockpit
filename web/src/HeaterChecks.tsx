import { useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import { heaterCheckVerdict, type HeaterSignal } from './heaterCheckVerdict';

type Evidence = { provenKwh: number; defrostKwh: number; offSignalKwh: number; signal?: HeaterSignal | null; unclassifiedKwh?: number; derivedSeconds?: number };
type Mild = Evidence & { from: number; to: number; status: string; reasonCode: string; methodVersion: string;
  mildDays: number; assessedHeatingDays: number; excludedDays: number; unknownSeconds: number; sources: string[];
  days: { date: string; temperatureSeconds: number; meanTemperatureC: number | null; mild: boolean; assessedHeatingDay: boolean; unknownSeconds: number; energy: Evidence }[] };
type Dhw = Evidence & { from: number; to: number; status: string; reasonCode: string; methodVersion: string; sources: string[];
  eligibleCharges: number; excludedCharges: number; excludedSeconds: number; sterilizationCharges: number; incompleteSterilizationCharges: number;
  inputKwh: number; sharePercent: number | null; derivedSeconds: number; sterilizationKwh: number;
  sterilizationAuxiliaryKwh: number; sterilizationDefrostKwh: number; exclusions: { reason: string; count: number }[] };
export type HeaterChecksResult = { mildWeather: Mild; normalDhw: Dhw };
const reasons: Record<string, string> = {
  sourceChanges: 'Gespeicherte Konfigurationsstände der Strommessung verhindern einen gemeinsamen Energievergleich.',
  insufficientWeather: 'Keine ausreichend belegten milden Tage: erforderlich sind mindestens 20 Stunden Temperaturaufzeichnung und mindestens 5 °C Tagesmittel.',
  missingMeter: 'Ein vollständiger gemessener Zusatzstromkanal fehlt.',
  incompleteEvidence: 'Strommessungen oder Heizstab- und Abtauzustände fehlen.',
  insufficientMildDays: 'Für eine positive Bewertung fehlen drei ausreichend belegte milde Heiztage.',
  tooFewCharges: 'Für die Bewertung sind mindestens zehn vollständig belegte normale Ladungen erforderlich.',
  insufficientEnergy: 'Die bewertbaren Ladungen benötigen zusammen mindestens 0,2 kWh Strom.',
  unobservedBoundary: 'Ladungsbeginn oder -ende nicht beobachtet',
  unknownSterilization: 'Desinfektionszustand unbekannt',
  missingMeterPairs: 'Unvollständige Strommessung',
  unknownHeaterOrDefrost: 'Heizstab- oder Abtauzustand unbekannt',
};
const kwh = (value: number) => `${chartNumber(value)} kWh`;
function EvidenceValues({ value }: { value: Evidence }) {
  return <dl className="diagnostics-metrics">
    <div><dt>{t('Nachgewiesener Heizstabstrom ohne Abtauen')}</dt><dd>{kwh(value.provenKwh)}</dd></div>
    <div><dt>{t('Heizstabstrom beim Abtauen')}</dt><dd>{kwh(value.defrostKwh)}</dd></div>
    <div><dt>{t('Zusatzkanal bei ausgeschaltetem Heizstabsignal')}</dt><dd>{kwh(value.offSignalKwh)}</dd></div>
    {value.unclassifiedKwh !== undefined && <div><dt>{t('Kontext nicht zugeordnet')}</dt><dd>{kwh(value.unclassifiedKwh)}</dd></div>}
    {value.derivedSeconds !== undefined && <div><dt>{t('Abgeleitete Betriebsart')}</dt><dd>{duration(value.derivedSeconds)}</dd></div>}
  </dl>;
}
function Heading({ title, value, positive, negative, limitation }: { title: string; value: Mild | Dhw; positive: string; negative: string; limitation: string }) {
  const verdict = heaterCheckVerdict(value);
  const normal = verdict.tone === 'positive', attention = verdict.tone === 'negative';
  const limits = [verdict.noUse && value.signal!.unknownSeconds > 0 ? t('eingeschränkt: {0} ohne gültiges Heizstabsignal', [duration(value.signal!.unknownSeconds)]) : '', limitation].filter(Boolean).join('; ');
  return <><h3 className="plant-check-category">{t(title)}</h3>
    <span className="plant-check-tone">{normal ? '✓ ' + t('Positiv') : attention ? '⚠ ' + t('Negativ') : 'ⓘ ' + t('Neutral')}</span>
    <h4 className="plant-check-verdict">{t(verdict.noUse ? 'Kein Heizstabeinsatz in belegten Abschnitten beobachtet' : normal ? positive : attention ? negative : 'Heizstabeinsatz noch nicht bewertbar')}
      {value.status === 'notAssessable' && !verdict.noUse ? <> <span className="plant-check-limitation">({t(reasons[value.reasonCode] ?? 'Strommessungen oder Heizstab- und Abtauzustände fehlen.')})</span></>
        : limits && <> <span className="plant-check-limitation">({limits})</span></>}
    </h4><p>{chartTime(value.from * 1000)} – {chartTime(value.to * 1000)}</p></>;
}
function EvidenceScope({ value }: { value: Mild | Dhw }) {
  const signal = value.signal;
  const changed = value.sources.length > 1 || value.reasonCode === 'sourceChanges' || ('exclusions' in value && value.exclusions.some(e => e.reason === 'sourceChanges'));
  return <>
    {signal && <><p>{t('Signalbeobachtung über das gesamte Kartenfenster, einschließlich energetisch ausgeschlossener Abschnitte. Sie ist vom Energievergleich getrennt.')}</p>
      <dl className="diagnostics-metrics">
        <div><dt>{t('Heizstabsignal ausgewertet')}</dt><dd>{duration(signal.coveredSeconds)}</dd></div>
        <div><dt>{t('Heizstabsignal aktiv')}</dt><dd>{duration(signal.activeSeconds)}</dd></div>
        <div><dt>{t('Ohne gültiges Heizstabsignal')}</dt><dd>{duration(signal.unknownSeconds)}</dd></div>
      </dl></>}
    {changed && <p className="settings-help">{value.sources.length > 1 ? t('Gespeicherte Konfigurationsstände der Strommessung: {0}. Quellenwechsel betreffen den Energievergleich und belegen keinen Heizstabeinsatz.', [value.sources.length]) : t('Ladungen mit Quellenwechsel sind vom Energievergleich ausgeschlossen.')}</p>}
    <p className="heater-energy-assessment" data-energy-status={value.status}>{t('Energievergleich')}: {t(value.status === 'notAssessable' ? 'Energievergleich nicht gemeinsam bewertbar' : value.status === 'attention' ? 'Warnschwelle überschritten' : 'Innerhalb der Warnschwelle im bewertbaren Kollektiv')}
      {value.status === 'notAssessable' && <> · {t(reasons[value.reasonCode] ?? 'Strommessungen oder Heizstab- und Abtauzustände fehlen.')}</>}
    </p>
  </>;
}
export function HeaterChecks({ until, onOpen }: { until: number; onOpen: (from: number, to: number, metricKey: string, label: string) => void }) {
  useLanguage();
  const [data, setData] = useState<HeaterChecksResult | null>(null);
  const [failed, setFailed] = useState(false);
  const [retry, setRetry] = useState(0);
  useEffect(() => {
    const request = new AbortController(); setData(null); setFailed(false);
    void sessionFetch('/api/v1/diagnostics/heaters?' + new URLSearchParams({ to: new Date(until * 1000).toISOString() }), { signal: request.signal, cache: 'no-store' })
      .then(async response => { if (!response.ok) throw new Error(); const result = await response.json() as HeaterChecksResult;
        if (!request.signal.aborted) setData(result); })
      .catch(() => { if (!request.signal.aborted) setFailed(true); });
    return () => request.abort();
  }, [until, retry]);
  if (failed) return <p role="alert">{t('Heizstabprüfungen konnten nicht geladen werden.')} <Button onClick={() => setRetry(retry + 1)}>{t('Neu laden')}</Button></p>;
  if (!data) return <p role="status">{t('Heizstabprüfungen werden geladen.')}</p>;
  const m = data.mildWeather, d = data.normalDhw;
  return <div className="plant-check-findings heater-check-findings">
    <p>{t('Bewertet wird der gemessene interne Heizstab zusammen mit seinem Einschalt- und Abtausignal. Fehlende Energie wird nicht ergänzt; Arbeitszahlen bleiben unverändert.')}</p>
    <section className="diagnostics-finding" data-tone={heaterCheckVerdict(m).tone} aria-label={t('Heizstab bei mildem Wetter')}>
      <Heading title="Heizstab bei mildem Wetter" value={m} positive="Kein auffälliger Heizstabeinsatz an belegten milden Heiztagen" negative="Erhöhter Heizstabeinsatz bei mildem Wetter" limitation={m.excludedDays > 0 || m.unknownSeconds > 0 ? t('eingeschränkt: {0} Tage mit fehlenden Belegen, {1} unbelegte Zeit an milden Tagen', [m.excludedDays, duration(m.unknownSeconds)]) : ''} />
      <EvidenceScope value={m} />
      <p>{t('Für den Energievergleich gelten eigene Mindestdaten und Schwellen.')} {t('Sieben volle Kalendertage (Europe/Berlin), ohne den Endtag. Mild: Tagesmittel mindestens 5 °C bei mindestens 20 Stunden Temperaturaufzeichnung. Ab 2 kWh Heizstabstrom beim Heizen ohne Abtauen negativ; unterhalb erst ab drei belegten milden Heiztagen positiv.')}</p>
      <p>{t('Milde Tage: {0}; vollständig belegte milde Heiztage: {1}; Tage mit fehlenden Belegen: {2}.', [m.mildDays, m.assessedHeatingDays, m.excludedDays])}</p>
      <EvidenceValues value={m} /><p>{t('Kontext nicht zugeordnet')}: {kwh(m.days.filter(day => day.mild).reduce((sum, day) => sum + (day.energy.unclassifiedKwh ?? 0), 0))} · {t('Abgeleitete Betriebsart')}: {duration(m.days.filter(day => day.mild).reduce((sum, day) => sum + (day.energy.derivedSeconds ?? 0), 0))}</p>
      <p>{t('Nicht belegte Zeit an milden Tagen')}: {duration(m.unknownSeconds)}</p>
      {m.days.map(day => <details key={day.date}><summary>{day.date} · {day.meanTemperatureC === null ? '—' : chartNumber(day.meanTemperatureC) + ' °C'} · {day.assessedHeatingDay ? t('Bewertbar') : day.mild ? t('Eingeschränkt beurteilbar') : t('Kein belegter milder Tag')}</summary>
        <p>{t('Temperaturaufzeichnung')}: {duration(day.temperatureSeconds)} · {t('Nicht belegte Zeit')}: {duration(day.unknownSeconds)}</p><EvidenceValues value={day.energy} />
      </details>)}
      <div className="diagnostics-links">{[['outsideTemperature', 'Außentemperatur'], ['alternativeHeaterPower', 'Gemessene Energie des Zusatzkanals'], ['internalHeaterState', 'Heizstabsignal aktiv']].map(([key, label]) => <Button key={key} onClick={() => onOpen(m.from, m.to, key, label)}>{t('Messwertverlauf öffnen')} · {t(label)}</Button>)}</div>
      {m.status === 'attention' && <p>{t('Prüfe Heizstabfreigabe und Bivalenzeinstellungen. Nachgewiesene Energie ist ein Anlass zur Prüfung, kein bestätigter Defekt.')}</p>}
      <details className="diagnostics-technical"><summary>{t('Technische Details')}</summary><p>{m.methodVersion} · {m.reasonCode}</p><p>{m.sources.join(' · ') || '—'}</p></details>
    </section>
    <section className="diagnostics-finding" data-tone={heaterCheckVerdict(d).tone} aria-label={t('Heizstab bei normalen Warmwasserladungen')}>
      <Heading title="Heizstab bei normalen Warmwasserladungen" value={d} positive="Heizstabanteil der bewertbaren normalen Ladungen unauffällig" negative="Erhöhter Heizstabanteil bei normalen Warmwasserladungen" limitation={d.excludedCharges > 0 ? t('eingeschränkt: {0} Ladungen wegen fehlender Belege ausgeschlossen', [d.excludedCharges]) : ''} />
      <EvidenceScope value={d} />
      <p>{t('Für den Energievergleich gelten eigene Mindestdaten und Schwellen.')} {t('30 Tage bis zum gewählten Ende, nach Ladungsende. Ab zehn vollständig belegten normalen Ladungen: mehr als 10 % Heizstabanteil ohne Abtauen negativ, bis einschließlich 10 % positiv. Nenner ist der gesamte Ladestrom einschließlich Zusatzkanal und Abtauung, ohne Stillstandsstrom.')}</p>
      <dl className="diagnostics-metrics">
        <div><dt>{t('Bewertbare normale Ladungen')}</dt><dd>{d.eligibleCharges}</dd></div>
        <div><dt>{t('Ausgeschlossene Ladungen')}</dt><dd>{d.excludedCharges} · {duration(d.excludedSeconds)}</dd></div>
        <div><dt>{t('Heizstabanteil')}</dt><dd>{d.sharePercent === null ? '—' : chartNumber(d.sharePercent) + ' %'}</dd></div>
        <div><dt>{t('Gesamter Ladestrom')}</dt><dd>{kwh(d.inputKwh)}</dd></div>

      </dl>
      <EvidenceValues value={d} />
      <dl className="diagnostics-exclusions">{d.exclusions.map(e => <div key={e.reason}><dt>{t(reasons[e.reason] ?? 'Unvollständige Strommessung')}</dt><dd>{e.count}</dd></div>)}</dl>
      <p>{t('Gemeldete Desinfektionsladungen (separat)')}: {d.sterilizationCharges}; {t('davon unvollständig')}: {d.incompleteSterilizationCharges}. {t('Energie nur vollständig belegter Desinfektionsladungen')}: {t('Gesamter Ladestrom')}: {d.sterilizationCharges > d.incompleteSterilizationCharges ? kwh(d.sterilizationKwh) : '—'}; {t('Nachgewiesener Heizstabstrom ohne Abtauen')}: {d.sterilizationCharges > d.incompleteSterilizationCharges ? kwh(d.sterilizationAuxiliaryKwh) : '—'}; {t('Heizstabstrom beim Abtauen')}: {d.sterilizationCharges > d.incompleteSterilizationCharges ? kwh(d.sterilizationDefrostKwh) : '—'}</p>
      <p>{t('Desinfektionsladungen und unvollständige Ladungen zählen nicht zum Anteil. Unbekannter Desinfektionszustand wird nicht als normale Ladung behandelt. Fehlende Temperatur allein schließt eine Ladung nicht aus.')}</p>
      <div className="diagnostics-links">{[['dhwTemperature', 'Warmwasser'], ['alternativeHeaterPower', 'Gemessene Energie des Zusatzkanals'], ['internalHeaterState', 'Heizstabsignal aktiv']].map(([key, label]) => <Button key={key} onClick={() => onOpen(d.from, d.to, key, label)}>{t('Messwertverlauf öffnen')} · {t(label)}</Button>)}</div>
      {d.status === 'attention' && <p>{t('Prüfe Warmwasser-Solltemperatur, Ladeprogramm und Heizstabfreigabe. Ein hoher Anteil ist ein Anlass zur Prüfung, kein bestätigter Defekt.')}</p>}
      <details className="diagnostics-technical"><summary>{t('Technische Details')}</summary><p>{d.methodVersion} · {d.reasonCode}</p><p>{d.sources.join(' · ') || '—'}</p></details>
    </section>
  </div>;
}
