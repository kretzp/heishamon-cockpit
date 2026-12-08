import { lazy, Suspense, useEffect, useState } from 'react';
import { sessionFetch } from './Access';
import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';
import { OutdoorProfileEvidence } from './OutdoorEfficiency';
import { FlowValues, flowReasonText, isFlowReason } from './OutdoorFlowValues';
import { OutdoorSourceLimitNotice } from './OutdoorSourceLimitNotice';
import { WaermewachtCredits } from './WaermewachtCredits';
import { berlinToday, shiftDay, type OutdoorResult, type OutdoorComparisonResult,
  type OutdoorComparisonObservation as Observation } from './outdoorTypes';
const ComparisonChart = lazy(() => import('./OutdoorComparisonChart'));
type Range = { from: string; through: string };
type Ranges = { a: Range; b: Range };
const number = (v: number | null | undefined) => v == null ? '—' : chartNumber(v);
const percent = (s: number, all: number) => all > 0 ? chartNumber(Math.floor(s * 1000 / all) / 10) + ' %' : '—';
const reasons: Record<string, string> = {
  smallSample: 'Kleine Datenbasis – eingeschränkt vergleichbar', energyGaps: 'Vergleich beschreibt nur belegte Energieabschnitte.',
  noHeat: 'Keine positive Wärme gemessen; Heizstrom bleibt in der Bilanz.', insufficientEnergy: 'Arbeitszahl erst ab 0,5 kWh Klassenstrom und positiver Wärme.',
};
const reasonText = (reason: string, observation?: Observation): string => isFlowReason(reason)
  ? flowReasonText(reason,observation?.bin.flow) : t(reasons[reason]??'Nicht zugeordneter Ausschlussgrund');
function initialRanges(range: {from:string;to:string}): Ranges {
  const days=Math.round((Date.parse(range.to+'T00:00:00Z')-Date.parse(range.from+'T00:00:00Z'))/86400000);
  return {a:{from:range.from,through:shiftDay(range.to,-1)},b:{from:shiftDay(range.from,-days),through:shiftDay(range.from,-1)}};
}
function valid(range: Range): boolean {
  const start = Date.parse(range.from+'T00:00:00Z'); const end = Date.parse(range.through+'T00:00:00Z');
  return Number.isFinite(start) && Number.isFinite(end) && start >= 0 && end >= start && end-start < 30*86400000 && range.through < berlinToday();
}
function WindowSummary({ label, result }: { label: string; result: OutdoorResult }) {
  return <section className="outdoor-window" aria-label={label}><h3>{label}</h3>
    <p>{chartTime(result.from*1000)} – {chartTime(result.to*1000)} ({t('Ende ausschließlich')})</p>
    <OutdoorSourceLimitNotice seconds={result.sourceLimitSeconds} />
    <h4>{t(result.sourceLimitSeconds>0?'Ausgewertete Klassenenergien (Teilbilanz)':'Vollständig gemessene Klassenenergien')}</h4><dl className="diagnostics-metrics">
      <div><dt>{t('Wetterabdeckung des Zeitfensters')}</dt><dd>{percent(result.temperatureSeconds,result.expectedSeconds)}</dd></div>
      <div><dt>{t('Tageswetter ausreichend aufgezeichnet')}</dt><dd>{result.days.filter(d=>d.qualifiedWeather).length} / {result.days.length}</dd></div>
      <div><dt>{t('Elektrische Heizenergie')}</dt><dd>{number(result.classed.electricalKwh)} kWh</dd></div>
      <div><dt>{t('Wärmeenergie')}</dt><dd>{number(result.classed.thermalKwh)} kWh</dd></div>
      <div><dt>{t('Systemausfall – Laufzeit unbekannt')}</dt><dd>{duration(result.systemOutageSeconds)}</dd></div>
      <div><dt>{t('Vollständige Energie ohne Temperaturklasse')}</dt><dd>{number(result.unclassified.electricalKwh)} kWh / {number(result.unclassified.thermalKwh)} kWh</dd></div>
      <div><dt>{t('Bekannte Teilenergie unvollständiger Messungen')}</dt><dd>{number(result.incomplete.electricalKwh)} kWh / {number(result.incomplete.thermalKwh)} kWh</dd></div>
    </dl><p>{t('Energiereihenfolge: Strom / Wärme. Fehlende Werte werden nicht ergänzt.')}</p>
    {result.sources.length > 1 && <p>{t('Mehrere Messkonfigurationen vorhanden; sie bleiben getrennt.')}</p>}
    {(result.unclassified.seconds > 0 || result.incomplete.seconds > 0 || result.systemOutageSeconds > 0) && <p>{t('Vergleich beschreibt nur belegte Energieabschnitte.')}</p>}
  </section>;
}
function ObservationValues({ label, observation }: { label: string; observation?: Observation }) {
  if (!observation) return <section className="outdoor-window"><h4>{label}</h4><p>{t('In diesem Zeitraum nicht beobachtet.')}</p></section>;
  const b=observation.bin;
  return <section className="outdoor-window" aria-label={label}><h4>{label} · {t('Heiz-Arbeitszahl')}: {number(b.energy.performanceFactor)}</h4>
    {observation.reasons.filter(reason=>!isFlowReason(reason)).map(reason=><p key={reason}>{reasonText(reason,observation)}</p>)}
    <dl className="diagnostics-metrics">
      <div><dt>{t('Heiztage')}</dt><dd>{b.heatingDays}</dd></div>
      <div><dt>{t('Elektrische Heizenergie')}</dt><dd>{number(b.energy.electricalKwh)} kWh</dd></div>
      <div><dt>{t('Wärmeenergie')}</dt><dd>{number(b.energy.thermalKwh)} kWh</dd></div>
      <div><dt>{t('Tageswetter Ø / Minimum / Maximum')}</dt><dd>{number(observation.meanWeatherC)} / {number(observation.minimumWeatherC)} / {number(observation.maximumWeatherC)} °C</dd></div>
      <div><dt>{t('Gemeinsame Energiedaten')}</dt><dd>{duration(b.energy.seconds)} · {percent(b.energy.seconds,b.observedHeatingSeconds)}</dd></div>
      <div><dt>{t('Davon Abtauzeit')}</dt><dd>{duration(b.energy.defrostSeconds)} · {percent(b.energy.defrostSeconds,b.energy.seconds)}</dd></div>
      <div><dt>{t('Davon mit abgeleiteter Betriebsart')}</dt><dd>{duration(b.energy.derivedSeconds)}</dd></div>
    </dl><FlowValues flow={b.flow} /></section>;
}
export default function OutdoorComparison({ initialRange }: { initialRange: {from:string;to:string} }) {
  useLanguage();
  const [draft,setDraft]=useState<Ranges>(()=>initialRanges(initialRange));
  const [applied,setApplied]=useState<Ranges|null>(null);
  const [result,setResult]=useState<OutdoorComparisonResult|null>(null);
  const [failed,setFailed]=useState(false);const [timeout,setTimeoutError]=useState(false);const [invalid,setInvalid]=useState(false);
  const [selectedA,setA]=useState('');const [selectedB,setB]=useState('');
  useEffect(()=>{
    if (!applied) return;
    const request=new AbortController();setFailed(false);setTimeoutError(false);setResult(null);
    const query=new URLSearchParams({fromA:applied.a.from,toA:shiftDay(applied.a.through,1),fromB:applied.b.from,toB:shiftDay(applied.b.through,1)});
    void sessionFetch('/api/v1/diagnostics/outdoor-comparison?'+query,{signal:request.signal,cache:'no-store'})
      .then(async response=>{
        const data=await response.json();if(!response.ok){if(!request.signal.aborted)setTimeoutError(data.errorCode==='outdoor_comparison_timeout');throw new Error();}
        if(request.signal.aborted)return;
        const comparison=data as OutdoorComparisonResult;setResult(comparison);
        const a=comparison.sources.filter(s=>s.aId);const b=comparison.sources.filter(s=>s.bId);
        setA(a.length===1?a[0].id:'');setB(b.length===1?b[0].id:'');
      }).catch(()=>{if(!request.signal.aborted)setFailed(true);});
    return ()=>request.abort();
  },[applied]);
  const sourceA=result?.sources.find(s=>s.id===selectedA);const sourceB=result?.sources.find(s=>s.id===selectedB);
  const same=!!sourceA && !!sourceB && sourceA.id===sourceB.id;
  const rows=result?.classes.map(row=>({lowerC:row.lowerC,upperC:row.upperC,a:row.a.find(o=>o.bin.sourceId===sourceA?.aId),b:row.b.find(o=>o.bin.sourceId===sourceB?.bId)})).filter(row=>row.a||row.b)??[];
  const common=rows.filter(row=>row.a?.bin.energy.performanceFactor!=null && row.b?.bin.energy.performanceFactor!=null).length;
  const selectedReasons=[...new Set(rows.flatMap(row=>[...(row.a?.reasons??[]),...(row.b?.reasons??[])]))];
  return <div className="diagnostics"><section className="panel diagnostics-panel" aria-label={t('Vergleich zweier Zeiträume')}>
    <h2>{t('Vergleich zweier Zeiträume')}</h2>
    <p>{t('Heiz-Arbeitszahlen bei ähnlichem Tageswetter, mit Vorlauf-Ist und Vorlauf-Soll. Beobachtete Unterschiede belegen keine Ursache oder Einsparung.')}</p>
    <form onSubmit={event=>{event.preventDefault();if(!valid(draft.a)||!valid(draft.b)){setInvalid(true);return;}setInvalid(false);setResult(null);setApplied({...draft});}}>
      <div className="outdoor-comparison-grid">{(['a','b'] as const).map(side=><fieldset key={side}><legend>{t(side==='a'?'Zeitraum A':'Zeitraum B')}</legend>
        <label>{t('Von · Berlin')}<input type="date" required min="1970-01-01" max={shiftDay(berlinToday(),-1)} value={draft[side].from} onChange={event=>setDraft({...draft,[side]:{...draft[side],from:event.target.value}})} /></label>
        <label>{t('Bis einschließlich · Berlin')}<input type="date" required min="1970-01-01" max={shiftDay(berlinToday(),-1)} value={draft[side].through} onChange={event=>setDraft({...draft,[side]:{...draft[side],through:event.target.value}})} /></label>
      </fieldset>)}</div>
      <div className="diagnostics-links"><Button type="button" onClick={()=>setDraft({a:draft.b,b:draft.a})}>{t('Zeiträume tauschen')}</Button><Button type="submit">{t('Vergleich laden')}</Button></div>
    </form>
    {invalid&&<p role="alert">{t('Wähle je Zeitraum 1 bis 30 abgeschlossene Kalendertage.')}</p>}
    {!applied&&<p>{t('Datumsbereiche prüfen und Vergleich laden. Zeitraum B ist zunächst der vorherige gleich lange Bereich.')}</p>}
    {applied&&!result&&!failed&&<p role="status">{t('Vergleich wird geladen.')}</p>}
    {failed&&<p role="alert">{t(timeout?'Vergleich benötigt zu lange. Bitte Zeiträume verkürzen.':'Vergleich konnte nicht geladen werden.')} <Button onClick={()=>setApplied(applied?{...applied}:null)}>{t('Neu laden')}</Button></p>}
    {result&&<>
      <div className="outdoor-comparison-grid"><WindowSummary label={t('Zeitraum A')} result={result.a}/><WindowSummary label={t('Zeitraum B')} result={result.b}/></div>
      {result.overlapDays>0&&<p>{t('Die Zeiträume teilen {0} Tage. Die Beobachtungen sind nicht unabhängig.',[result.overlapDays])}</p>}
      {result.a.from===result.b.from&&result.a.to===result.b.to&&<p>{t('Identische Zeiträume')}</p>}
      {result.differentLengths&&<p>{t('Zeiträume unterschiedlich lang – Tage und Datenabdeckung je Klasse beachten.')}</p>}
      <div className="outdoor-comparison-grid">{(['a','b'] as const).map(side=><label key={side}>{t(side==='a'?'Messkonfiguration A':'Messkonfiguration B')}
        <select value={side==='a'?selectedA:selectedB} onChange={event=>(side==='a'?setA:setB)(event.target.value)}><option value="">{t('Messkonfiguration wählen')}</option>
          {result.sources.filter(s=>side==='a'?s.aId:s.bId).map(s=><option key={s.id} value={s.id}>{t('Messkonfiguration {0}',[result.sources.indexOf(s)+1])} · {s.electricalSource==='alternative-mqtt'?t('Externer Wärmepumpen-Stromzähler'):'HeishaMon Extra'}</option>)}</select></label>)}</div>
      {sourceA&&sourceB?<>
        <h3>{t('Arbeitszahlen in {0} gemeinsamen Temperaturklassen gegenübergestellt',[common])} ({!same?t('unterschiedliche Messkonfigurationen'):selectedReasons.length?reasonText(selectedReasons[0]):t('Beobachtung ohne Ursachennachweis')})</h3>
        <p>{t(same?'Gleiche aufgezeichnete Messkonfiguration; unveränderte Messbedingungen sind dadurch nicht nachgewiesen.':'Unterschiedliche Messkonfigurationen – AZ-Werte getrennt lesen. Ein Unterschied kann auch aus der Strommessung stammen.')}</p>
        {selectedReasons.map(reason=><p key={reason}>{reasonText(reason)}</p>)}
        {common===0&&<p>{t('Kein gemeinsamer Temperaturbereich mit auswertbaren Arbeitszahlen.')}</p>}
        <Suspense fallback={<p role="status">{t('Diagramm wird geöffnet …')}</p>}><ComparisonChart rows={rows}/></Suspense>
        {rows.map(row=>{const firstReason=[...(row.a?.reasons??[]),...(row.b?.reasons??[])][0];
          const observation=row.a?.reasons.includes(firstReason)?row.a:row.b;
          return <article className="outdoor-bin" key={row.lowerC}>
          <h3>{t('{0} bis unter {1} °C',[number(row.lowerC),number(row.upperC)])} · A {number(row.a?.bin.energy.performanceFactor)} · B {number(row.b?.bin.energy.performanceFactor)} ({!same?t('unterschiedliche Messkonfigurationen'):!row.a||!row.b?t('nur einseitig beobachtet'):firstReason?reasonText(firstReason,observation):t('Beobachtung ohne Ursachennachweis')})</h3>
          <div className="outdoor-comparison-grid"><ObservationValues label={t('Zeitraum A')} observation={row.a}/><ObservationValues label={t('Zeitraum B')} observation={row.b}/></div>
          {same&&row.a?.bin.flow?.comparisonReady&&row.b?.bin.flow?.comparisonReady&&<p>{t('Unterschied der gepaarten Vorlaufmittel B − A: Ist {0} K, Soll {1} K. Keine Effizienzkorrektur.',[number(row.b.bin.flow.pairedActualMeanC!-row.a.bin.flow.pairedActualMeanC!),number(row.b.bin.flow.pairedTargetMeanC!-row.a.bin.flow.pairedTargetMeanC!)])}</p>}
        </article>;})}
      </>:<p>{t('Bitte je Zeitraum eine Messkonfiguration auswählen. Weitere Quellen bleiben unten einsehbar.')}</p>}
      <p>{t('Vorlaufkontext: aktiver regulärer Heizbetrieb in vollständigen Klassenenergieintervallen, ohne Abtauung. Prozentwerte beziehen sich auf diese Dauer. Ist − Soll verwendet nur gemeinsame Messzeiten.')}</p>
      <p>{t('Vorlaufvergleich erst ab 80 % gemeinsamer Abdeckung und einer Stunde je Seite, ohne unbekannte Aktivitätszeit. Orientierungswerte, keine statistische Sicherheit.')}</p>
      <p>{t('Ähnliche Temperaturklassen garantieren keine gleichen Bedingungen. Vorlauf, Abtauung, Wetterverteilung und Gebäudelast können Unterschiede erklären.')}</p>
      {(['a','b'] as const).map(side=><details key={side}><summary>{t(side==='a'?'Zeitraum A – alle Messkonfigurationen und Tagesdetails':'Zeitraum B – alle Messkonfigurationen und Tagesdetails')}</summary>
        <OutdoorProfileEvidence result={result[side]} sourceLabels={Object.fromEntries(result.sources.flatMap((s,i)=>{const id=side==='a'?s.aId:s.bId;return id?[[id,t('Messkonfiguration {0}',[i+1])]]:[];}))}/></details>)}
      <details className="diagnostics-technical"><summary>{t('Technische Details')}</summary><p>{result.methodVersion}</p>{result.sources.map(s=><p key={s.id}>{s.electricalSource}:{s.generation}</p>)}</details>
    </>}
  </section><WaermewachtCredits/></div>;
}
