import { SourcePages, useSourcePage } from './SourcePages';
import { SourceProvenance } from './SourceProvenance';
import { lazy, Suspense, useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import { FlowValues } from './OutdoorFlowValues';
import { OutdoorSourceLimitNotice } from './OutdoorSourceLimitNotice';
import { WaermewachtCredits } from './WaermewachtCredits';
import { berlinToday, shiftDay, type OutdoorBin, type OutdoorDay, type OutdoorEnergy, type OutdoorResult } from './outdoorTypes';
const ProfileChart = lazy(() => import('./OutdoorProfileChart'));
const Comparison = lazy(() => import('./OutdoorComparison'));
const MetricChartDialog = lazy(() => import('./charts/MetricChartDialog'));
const number = (v: number | null) => v === null ? '—' : chartNumber(v);
const kwh = (v: number | null) => v === null ? '—' : chartNumber(v) + ' kWh';
const coverage = (seconds: number, expected: number) => expected > 0 ? chartNumber(Math.floor(seconds*1000/expected)/10) + ' %' : '—';
const reasons: Record<string, string> = { dataGap: 'Fehlende oder nicht benachbarte Messwerte', restart: 'Neustart der Aufzeichnung',
  invalidSource: 'Stromquelle nicht verlässlich aufgezeichnet', sourceLimit: 'Zu viele Quellenwechsel: Zeitraum verkürzen',
  invalidPower: 'Leistungsdaten fehlen oder sind nicht verwendbar', unknown: 'Betriebsart unbekannt',
  unknownAuxiliary: 'Zusatzleistung unbekannt', missingOutdoorTemperature: 'Außentemperatur im Energieintervall fehlt',
  insufficientWeatherDay: 'Tageswetter hat weniger als 20 Stunden Aufzeichnung', unpairedSample: 'Letzter Messwert ohne originales Energiepaar' };
function EnergyValues({ value }: { value: OutdoorEnergy }) {
  return <dl className="diagnostics-metrics">
    <div><dt>{t('Wärmeenergie')}</dt><dd>{kwh(value.thermalKwh)}</dd></div>
    <div><dt>{t('Elektrische Heizenergie')}</dt><dd>{kwh(value.electricalKwh)}</dd></div>
    <div><dt>{t('Davon Zusatzkanal')}</dt><dd>{kwh(value.auxiliaryKwh)}</dd></div>
    <div><dt>{t('Davon Abtaustrom')}</dt><dd>{kwh(value.defrostKwh)}</dd></div>
    <div><dt>{t(value.complete ? 'Gemeinsame Energiedaten' : 'Zeit mit unvollständigen Energiedaten')}</dt><dd>{duration(value.seconds)}</dd></div>
    <div><dt>{t('Davon mit abgeleiteter Betriebsart')}</dt><dd>{duration(value.derivedSeconds)}</dd></div>
    <div><dt>{t('Davon Abtauzeit')}</dt><dd>{duration(value.defrostSeconds)}</dd></div>
    <div><dt>{t(value.complete ? 'Gültige Energieintervalle' : 'Unvollständige Energieintervalle')}</dt><dd>{value.intervals}</dd></div>
  </dl>;
}
function DayEvidence({ day }: { day: OutdoorDay }) {
  return <><p>{t('Betriebszustände nicht sicher aufgezeichnet')}: {duration(day.unknownStateSeconds)} · {t('Systemausfall – Laufzeit unbekannt')}: {duration(day.systemOutageSeconds)}</p>
    <p>{t('Ausschlussgründe des Tages (alle Messkonfigurationen)')}</p>
    <dl className="diagnostics-exclusions">{day.exclusions.map(e=><div key={e.reason}><dt>{t(reasons[e.reason]??'Nicht zugeordneter Ausschlussgrund')}</dt><dd>{duration(e.seconds)}</dd></div>)}</dl></>;
}
function ClassSummary({ bin }: { bin: OutdoorBin }) {
  return <><h4>{t('{0} bis unter {1} °C', [number(bin.lowerC), number(bin.upperC)])} · {t('Heiz-Arbeitszahl')}: {number(bin.energy.performanceFactor)}</h4>
    <p>{t('Heiztage: {0}', [bin.heatingDays])} · {bin.smallSample ? t('Kleine Datenbasis – eingeschränkt vergleichbar') : t('Mindestens sieben Heiztage; Datenabdeckung weiter beachten.')}</p>
    {bin.energy.performanceFactor === null && <p>{t(bin.energy.thermalKwh === 0 ? 'Keine positive Wärme gemessen; Heizstrom bleibt in der Bilanz.' : 'Arbeitszahl erst ab 0,5 kWh Klassenstrom und positiver Wärme.')}</p>}
    <p>{t('Energiepaarabdeckung innerhalb zugeordneter Heizbetriebsart')}: {coverage(bin.energy.seconds, bin.observedHeatingSeconds)}</p>
    <EnergyValues value={bin.energy} /></>;
}
function SingleOutdoorEfficiency({ initialRange, onRangeChange }: { initialRange: { from: string; to: string }; onRangeChange: (range: {from:string;to:string})=>void }) {
  useLanguage();
  const today = berlinToday();
  const recent = (days: number) => ({ from: shiftDay(today, -days), to: today });
  const [range, setRange] = useState(() => initialRange);
  const [from, setFrom] = useState(range.from); const [through, setThrough] = useState(shiftDay(range.to,-1));
  const [result, setResult] = useState<OutdoorResult | null>(null);
  const [failed, setFailed] = useState(false); const [timedOut, setTimedOut] = useState(false); const [invalid, setInvalid] = useState(false);

  function choose(next: { from: string; to: string }) { onRangeChange(next); setInvalid(false); setResult(null); setFailed(false); setRange(next); setFrom(next.from); setThrough(shiftDay(next.to,-1)); }
  useEffect(() => {
    const request = new AbortController(); setTimedOut(false);
    void sessionFetch('/api/v1/diagnostics/outdoor-efficiency?' + new URLSearchParams(range), { signal: request.signal, cache: 'no-store' })
      .then(async response => { const data = await response.json(); if (!response.ok) { if (!request.signal.aborted) setTimedOut(data.errorCode === 'outdoor_analysis_timeout'); throw new Error(); }
        if (!request.signal.aborted) setResult(data as OutdoorResult); })
      .catch(() => { if (!request.signal.aborted) setFailed(true); });
    return () => request.abort();
  }, [range]);
  return <div className="diagnostics">
    <section className="panel diagnostics-panel" aria-label={t('Außentemperaturvergleich')}>
      <h2>{t('Außentemperaturvergleich')}</h2>
      <p>{t('Ein Zeitraum, feste 2-°C-Klassen nach Außentemperatur-Tagesmittel. Klassen-Arbeitszahl aus den Energiesummen, ohne Bereitschaftsstrom.')}</p>
      <p className="settings-help">{t('Nur abgeschlossene Kalendertage in Europe/Berlin. Weniger als sieben Heiztage bleiben mit Einschränkung sichtbar. Keine automatische Störungsbewertung.')}</p>
      <form className="diagnostics-range" onSubmit={event => {
        event.preventDefault(); const a=Date.parse(from+'T00:00:00Z'), b=Date.parse(through+'T00:00:00Z');
        if (!Number.isFinite(a) || !Number.isFinite(b) || a < 0 || b < a || b-a >= 30*86400000 || through >= today) { setInvalid(true); return; }
        choose({ from, to: shiftDay(through,1) });
      }}>
        <div className="diagnostics-links"><Button type="button" onClick={() => choose(recent(7))}>{t('Letzte 7 abgeschlossene Tage')}</Button><Button type="button" onClick={() => choose(recent(30))}>{t('Letzte 30 abgeschlossene Tage')}</Button></div>
        <div className="diagnostics-links"><label>{t('Von · Berlin')}<input type="date" value={from} min="1970-01-01" max={shiftDay(today,-1)} required onChange={e=>setFrom(e.target.value)} /></label>
          <label>{t('Bis einschließlich · Berlin')}<input type="date" value={through} min="1970-01-01" max={shiftDay(today,-1)} required onChange={e=>setThrough(e.target.value)} /></label>
          <Button type="submit">{t('Zeitraum anwenden')}</Button></div>
      </form>
      {invalid && <p role="alert">{t('Wähle 1 bis 30 abgeschlossene Kalendertage.')}</p>}
      {failed && <p role="alert">{t(timedOut ? 'Temperaturprofil benötigt zu lange. Bitte Zeitraum verkürzen.' : 'Temperaturprofil konnte nicht geladen werden.')} <Button onClick={() => choose({ ...range })}>{t('Neu laden')}</Button></p>}
      {!result && !failed && <p role="status">{t('Temperaturprofil wird geladen.')}</p>}
      {result && <OutdoorProfileEvidence result={result} />}
    </section><WaermewachtCredits />

  </div>;
}

export function OutdoorProfileEvidence({ result, sourceLabels }: { result: OutdoorResult; sourceLabels?: Record<string, string> }) {
  const [detail, setDetail] = useState<{ day: OutdoorDay; key: string; label: string } | null>(null);
  const pages = useSourcePage(result.sources);
  const visibleIds = new Set(pages.visible.map(s => s.id));
  const labels = sourceLabels ?? Object.fromEntries(result.sources.map((s, i) => [s.id, t('Messkonfiguration {0}', [i + 1])]));
  return <>
    <>
        {result.analysisComplete && <p>{t('Alle vorhandenen Messdaten verarbeitet. Fehlende Messwerte bleiben ausgeschlossen.')}</p>}
        <p>{t('Ausgewerteter Zeitraum')}: {chartTime(result.from*1000)} – {chartTime(result.to*1000)} ({t('Ende ausschließlich')})</p>
        <OutdoorSourceLimitNotice seconds={result.sourceLimitSeconds} />
        <dl className="diagnostics-metrics">
          <div><dt>{t('Wetterabdeckung des Zeitfensters')}</dt><dd>{coverage(result.temperatureSeconds,result.expectedSeconds)} · {duration(result.temperatureSeconds)}</dd></div>
          <div><dt>{t('Bekannte zugeordnete Heizbetriebsart')}</dt><dd>{duration(result.observedHeatingSeconds)}</dd></div>
          <div><dt>{t('Betriebszustände nicht sicher aufgezeichnet')}</dt><dd>{duration(result.unknownStateSeconds)}</dd></div>
          <div><dt>{t('Systemausfall – Laufzeit unbekannt')}</dt><dd>{duration(result.systemOutageSeconds)}</dd></div>
          <div><dt>{t('Bereitschaftsstrom separat im Gesamtfenster')}</dt><dd>{kwh(result.standbyKwh)}</dd></div>
        </dl>
        <p>{t('Wetterdauer, zugeordnete Betriebsart und Verdichterlaufzeit sind unterschiedliche Größen. Unbekannte Zeiten können sich überschneiden und werden nicht addiert.')}</p>
        <p>{t('Messkonfigurationen bleiben getrennt. Ihre Kennungen belegen keinen physischen Zählerwechsel. Es gibt keine gemeinsame Arbeitszahl über unbestätigt verträgliche Quellen.')}</p>
        {result.bins.length === 0 ? <p>{t('Keine Heizenergieklasse mit ausreichender Temperaturzuordnung vorhanden.')}</p> : <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}><ProfileChart result={{ ...result, sources: pages.visible, bins: result.bins.filter(b => visibleIds.has(b.sourceId)) }} sourceLabels={labels} /></Suspense>}
        <SourcePages page={pages.page} total={result.sources.length} onChange={pages.setPage} />
        <div className="outdoor-sources">{pages.visible.map((source,index) => <section key={source.id} className="outdoor-source" aria-label={sourceLabels?.[source.id] ?? t('Messkonfiguration {0}',[pages.offset+index+1])}>
          <h3>{sourceLabels?.[source.id] ?? t('Messkonfiguration {0}',[pages.offset+index+1])} · {source.electricalSource==='alternative-mqtt'?t('Externer Wärmepumpen-Stromzähler'):'HeishaMon Extra'}</h3>
          <SourceProvenance value={source.provenance} />
          <p>{chartTime(source.from*1000)} – {chartTime(source.to*1000)}</p>
          {!result.bins.some(b=>b.sourceId===source.id) && <p>{t('Für diese Messkonfiguration ist keine Heizenergieklasse verfügbar. Teilmengen und Gründe stehen unter „Alle Tage und Ausschlussgründe“.')}</p>}
          {result.bins.filter(b=>b.sourceId===source.id).map(bin => <article key={bin.lowerC} className="outdoor-bin">
            <ClassSummary bin={bin} />
            <details><summary>{t('Zugehörige Heiztage anzeigen')}</summary>{bin.dates.map(date => {
              const day=result.days.find(d=>d.date===date)!; const data=day.sources.find(s=>s.sourceId===source.id)!;
              return <div className="outdoor-day" key={date}><h5>{date} · {number(day.meanTemperatureC)} °C</h5><p>{t('Temperaturaufzeichnung')}: {duration(day.temperatureSeconds)} · {t('Gültige Temperaturintervalle')}: {day.temperatureIntervals}</p>
                <EnergyValues value={data.classed} />{data.flow && <FlowValues flow={data.flow} />}<DayEvidence day={day} />
                <div className="diagnostics-links">{[['outsideTemperature','Außentemperatur'],['flowTemperature','Vorlauf'],['mainTargetTemperature','Vorlauf-Soll (Anlage)'],['heatPowerProduction','Wärmeenergie'],[source.electricalSource==='alternative-mqtt'?'alternativeHeatpumpPower':'heatPowerConsumption','Elektrische Quelle'],...(source.electricalSource==='alternative-mqtt'?[['alternativeHeaterPower','Davon Zusatzkanal']]:[]),['compressorFrequency','Verdichter']].map(([key,label])=><Button key={key} onClick={()=>setDetail({day,key,label})}>{t('Messwertverlauf öffnen')} · {t(label)}</Button>)}</div>
              </div>;
            })}</details>
          </article>)}
          <details className="diagnostics-technical"><summary>{t('Technische Details')}</summary><p>{source.electricalSource}:{source.generation}</p></details>
        </section>)}</div>
        <details><summary>{t('Vollständig gemessene Klassenenergien')}</summary><EnergyValues value={result.classed} /></details>
        <details><summary>{t('Vollständige Energie ohne Temperaturklasse')}</summary><EnergyValues value={result.unclassified} /></details>
        <details><summary>{t('Bekannte Teilenergie unvollständiger Messungen')}</summary><p>{t('Nur bekannte Komponenten, keine vollständige Bilanz und keine Arbeitszahl. Fehlende Energie wird nicht ergänzt.')}</p><EnergyValues value={result.incomplete} /></details>
        <details><summary>{t('Alle Tage und Ausschlussgründe')}</summary>{result.days.map(day=><div className="outdoor-day" key={day.date}>
          <h4>{day.date} · {number(day.meanTemperatureC)} °C</h4>
          <p>{t(day.qualifiedWeather?'Tageswetter ausreichend aufgezeichnet':'Tageswetter nicht ausreichend aufgezeichnet')} · {duration(day.temperatureSeconds)}</p>
          <DayEvidence day={day} />
          {day.unassignedIncomplete && <details><summary>{t('Bekannte Teilenergie ohne belegte Strommessung')}</summary><EnergyValues value={day.unassignedIncomplete} /></details>}
          {day.sources.filter(s=>visibleIds.has(s.sourceId)).map(s=><details key={s.sourceId}><summary>{sourceLabels?.[s.sourceId] ?? t('Messkonfiguration {0}',[result.sources.findIndex(g=>g.id===s.sourceId)+1])}</summary>
            <h5>{t('Vollständig gemessene Klassenenergien')}</h5><EnergyValues value={s.classed} />
            <h5>{t('Vollständige Energie ohne Temperaturklasse')}</h5><EnergyValues value={s.unclassified} />
            <h5>{t('Bekannte Teilenergie unvollständiger Messungen')}</h5><EnergyValues value={s.incomplete} />
          </details>)}
        </div>)}</details>
        <details className="diagnostics-technical"><summary>{t('Technische Details')}</summary><p>{result.methodVersion}</p>
          <p>{t('Tagesmittel aus Stundenmitteln; mindestens 20 Stunden tatsächliche Wetterdauer. Feste Klassen ohne Zusammenlegung. Wärme und Strom werden über originale Messpaare integriert.')}</p>
          <p>{t('Wärme stammt aus HeishaMon Extra; Heizstabwärme und negative Abtauwärme werden nicht hinzugeschätzt. Stromzähler müssen getrennte, passende Messgrenzen haben.')}</p>
        </details>
    </>
    {detail && <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}><MetricChartDialog metricKey={detail.key} label={detail.label} initialRange={{from:detail.day.from*1000,to:detail.day.to*1000}} fromPlantModel={false} onClose={()=>setDetail(null)} /></Suspense>}
  </>;
}

export function OutdoorEfficiency() {
  useLanguage();
  const [compare, setCompare] = useState(false);
  const [range, setRange] = useState(() => ({from:shiftDay(berlinToday(),-30),to:berlinToday()}));
  return <><label className="outdoor-compare-switch"><input type="checkbox" checked={compare} onChange={event => setCompare(event.target.checked)} />{t('Zweiten Zeitraum vergleichen')}</label>
    {compare ? <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}><Comparison initialRange={range} /></Suspense> : <SingleOutdoorEfficiency initialRange={range} onRangeChange={setRange} />}</>;
}
