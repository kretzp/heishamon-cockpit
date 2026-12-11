import { chartNumber } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { SourcePages, useSourcePage } from './SourcePages';
import { FlowValues } from './OutdoorFlowValues';
import type { OutdoorComparisonResult, OutdoorStandardization, OutdoorStandardizationSide } from './outdoorTypes';

const number = (v: number | null | undefined) => v == null ? '—' : chartNumber(v);
const coverage = (v: number | null) => v == null ? '—' : number(Math.floor(v * 1000) / 10) + ' %';
const reasons: Record<string, string> = {
  sourceMissing: 'Diese Stromquelle ist nur in einem Zeitraum vorhanden.',
  sourceLimit: 'Die Quellenauswertung ist unvollständig.',
  zeroHeatA: 'A enthält Klassen mit Stromverbrauch ohne Wärme.', zeroHeatB: 'B enthält Klassen mit Stromverbrauch ohne Wärme.',
  insufficientClasses: 'Weniger als zwei ausreichend belegte gemeinsame Temperaturklassen.',
  heatCoverageA: 'Gemeinsame Klassen enthalten weniger als 80 % der bekannten klassierten Wärme in A.',
  heatCoverageB: 'Gemeinsame Klassen enthalten weniger als 80 % der bekannten klassierten Wärme in B.',
  electricalCoverageA: 'Gemeinsame Klassen enthalten weniger als 80 % des bekannten klassierten Stroms in A.',
  electricalCoverageB: 'Gemeinsame Klassen enthalten weniger als 80 % des bekannten klassierten Stroms in B.',
  dataGaps: 'Nur belegte Abschnitte; unbekannte Zeiten und Systemausfälle stehen in den Zeitraumdetails.',
  unclassifiedEnergy: 'Energie ohne ausreichend belegtes Tageswetter bleibt ausgeschlossen.',
  incompleteEnergy: 'Unvollständige Energiepaare bleiben ausgeschlossen.',
  inferredMode: 'Enthält Abschnitte mit abgeleiteter Betriebsart.',
  missingClass: 'Temperaturklasse nicht beobachtet.', smallSample: 'Weniger als sieben Heiztage in dieser Klasse.',
  noHeat: 'Keine positive Wärme in dieser Klasse.', insufficientEnergy: 'Keine auswertbare AZ aus vollständigen Paaren ab 0,5 kWh Strom.',
};
const reason = (key: string) => t(reasons[key] ?? 'Nicht zugeordneter Ausschlussgrund');

function Side({ label, side }: { label: string; side: OutdoorStandardizationSide }) {
  const pair = (input: number | null, heat: number | null) => `${number(input)} / ${number(heat)} kWh`;
  return <section className="outdoor-window" aria-label={label}><h5>{label}</h5><dl className="diagnostics-metrics">
    <div><dt>{t('Gemessene Heiz-AZ')}</dt><dd>{number(side.measured.performanceFactor)}</dd></div>
    <div><dt>{t('Temperaturstandardisierte Heiz-AZ')}</dt><dd>{number(side.standardizedPerformanceFactor)}</dd></div>
    <div><dt>{t('Referenzstrom je 100 kWh Wärme')}</dt><dd>{number(side.referenceElectricalKwh)} kWh</dd></div>
    <div><dt>{t('Gemessener Klassenstrom / Klassenwärme')}</dt><dd>{pair(side.measured.electricalKwh, side.measured.thermalKwh)}</dd></div>
    <div><dt>{t('Wärme in gemeinsamen tragfähigen Klassen')}</dt><dd>{number(side.common.thermalKwh)} / {number(side.measured.thermalKwh)} kWh · {coverage(side.heatCoverage)}</dd></div>
    <div><dt>{t('Strom in gemeinsamen tragfähigen Klassen')}</dt><dd>{number(side.common.electricalKwh)} / {number(side.measured.electricalKwh)} kWh · {coverage(side.electricalCoverage)}</dd></div>
    <div><dt>{t('Gemeinsam belegte Klassenzeit')}</dt><dd>{duration(side.common.seconds)}</dd></div>
    <div><dt>{t('Davon mit abgeleiteter Betriebsart')}</dt><dd>{duration(side.common.derivedSeconds)}</dd></div>
    <div><dt>{t('Ausgeschlossene Klassen: Strom / Wärme')}</dt><dd>{pair(side.excluded.electricalKwh, side.excluded.thermalKwh)} · {duration(side.excluded.seconds)}</dd></div>
    <div><dt>{t('Ohne Temperaturklasse: Strom / Wärme')}</dt><dd>{pair(side.unclassified.electricalKwh, side.unclassified.thermalKwh)} · {duration(side.unclassified.seconds)}</dd></div>
    <div><dt>{t('Unvollständige Paare: bekannter Strom / bekannte Wärme')}</dt><dd>{pair(side.incomplete.electricalKwh, side.incomplete.thermalKwh)} · {duration(side.incomplete.seconds)}</dd></div>
  </dl></section>;
}
function Verdict({ result }: { result: OutdoorStandardization }) {
  const delta = result.referenceElectricalChangePercent;
  const headline = !result.ready ? t('Kein standardisierter Gesamtvergleich möglich') : delta != null && Math.abs(delta) >= .05
    ? t(delta < 0 ? 'B benötigt weniger Referenzstrom' : 'B benötigt mehr Referenzstrom') : t('Nahezu gleicher Referenzstrom');
  const constraints = result.reasons.length ? result.reasons : result.limitations;
  return <><h4>{headline}{constraints.length > 0 && <> ({reason(constraints[0])})</>}</h4>
    {result.ready && delta != null && <p>{t('Referenzstrom B gegenüber A: {0} %.', [number(delta)])}</p>}
    {[...result.reasons, ...result.limitations].map(key => <p key={key} className="standardization-notice"><span aria-hidden="true">ⓘ </span>{reason(key)}</p>)}</>;
}
export function OutdoorStandardizationResults({ result }: { result: OutdoorComparisonResult }) {
  const pages = useSourcePage(result.standardizations);
  return <section className="outdoor-standardization" aria-label={t('Temperaturstandardisiert')}><h3>{t('Temperaturstandardisiert')}</h3>
    <p>{t('Beide Zeiträume erhalten dieselbe Wärmeverteilung über gemeinsam belegte Außentemperaturklassen. Fehlende Messwerte werden nicht ergänzt.')}</p>
    <p>{t('Je Stromquelle: mindestens zwei gemeinsame Klassen mit je sieben Heiztagen und mindestens 80 % der bekannten klassierten Wärme und des Stroms auf beiden Seiten.')}</p>
    <p>{t('Heiztage können Teilabschnitte enthalten. Energieabdeckung beweist keine vollständige Zeitabdeckung; unbekannte Energiemengen sind nicht enthalten.')}</p>
    <SourcePages page={pages.page} total={result.standardizations.length} onChange={pages.setPage} />
    {pages.visible.map(s => { const index = result.sources.findIndex(source => source.id === s.sourceId);
      const source = result.sources[index];
      return <article className="outdoor-standardization-source" key={s.sourceId} aria-label={t('Messkonfiguration {0}', [index + 1])}>
        <h3>{t('Messkonfiguration {0}', [index + 1])} · {source?.electricalSource === 'alternative-mqtt' ? t('Externer Wärmepumpen-Stromzähler') : 'HeishaMon Extra'}</h3>
        <Verdict result={s} />
        <div className="outdoor-comparison-grid"><Side label={t('Zeitraum A')} side={s.a} /><Side label={t('Zeitraum B')} side={s.b} /></div>
        <details><summary>{t('Gemeinsame Temperaturklassen und Referenzgewichte')}</summary>
          {s.classes.map(c => <section key={c.lowerC}><h5>{t('{0} bis unter {1} °C', [number(c.lowerC), number(c.upperC)])}</h5>
            <p>{t('Referenz-Wärmeanteil')}: {coverage(c.referenceWeight)}</p>
            <div className="outdoor-comparison-grid">{(['a', 'b'] as const).map(side => {
              const bin = result[side].bins.find(bin => bin.sourceId === (side === 'a' ? source.aId : source.bId) && bin.lowerC === c.lowerC);
              return <section className="outdoor-window" key={side}><h5>{t(side === 'a' ? 'Zeitraum A' : 'Zeitraum B')}</h5>
                <p>{(side === 'a' ? c.aReasons : c.bReasons).map(reason).join(' ') || t('Ausreichend belegte Klasse')}</p>
                {bin && <><dl className="diagnostics-metrics">
                  <div><dt>{t('Heiztage')}</dt><dd>{bin.heatingDays}</dd></div>
                  <div><dt>{t('Gemeinsame Energiedaten')}</dt><dd>{duration(bin.energy.seconds)}</dd></div>
                  <div><dt>{t('Elektrische Heizenergie')}</dt><dd>{number(bin.energy.electricalKwh)} kWh</dd></div>
                  <div><dt>{t('Wärmeenergie')}</dt><dd>{number(bin.energy.thermalKwh)} kWh</dd></div>
                  <div><dt>{t('Heiz-Arbeitszahl')}</dt><dd>{number(bin.energy.performanceFactor)}</dd></div>
                </dl><FlowValues flow={bin.flow} /></>}
              </section>;
            })}</div>
          </section>)}
        </details>
      </article>;
    })}
    <p>{t('Referenzwerte sind eine Vergleichsbasis, keine gemessenen Energiemengen oder nachgewiesenen Einsparungen. Vorlauf, Raumtemperatur, Wind, Sonne und Abtaubedingungen können Unterschiede verursachen.')}</p>
    <p>{t('Bilanzgrenze: Heizbetrieb einschließlich zugeordnetem Abtauen und Zusatzstrom. Separat ausgewiesener Stillstandsstrom ist nicht enthalten.')}</p>
  </section>;
}
