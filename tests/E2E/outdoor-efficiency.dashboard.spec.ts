import { fulfillDiagnostic } from './diagnostic-stream-fixture';
import { test, expect } from './coverage-fixture';

test('outdoor profile accepts one bounded calendar period and exposes no invented energy', async ({ request }) => {
  const response = await request.get('/api/v1/diagnostics/outdoor-efficiency?from=2026-01-01&to=2026-01-08');
  expect(response.ok()).toBeTruthy();
  const data = await response.json(); expect(data.methodVersion).toBe('outdoor-efficiency-v2');
  expect(data.days).toHaveLength(7); expect(data.timeZone).toBe('Europe/Berlin');
  expect(data.bins).toHaveLength(0);
});
import type { OutdoorEnergy, OutdoorResult, OutdoorComparisonResult } from '../../web/src/outdoorTypes';

const energy = (heat: number | null, input: number | null, seconds: number, az: number | null): OutdoorEnergy => ({
  complete: true, thermalKwh: heat, electricalKwh: input, auxiliaryKwh: input === null ? null : 0,
  standbyKwh: 0, defrostKwh: 0, seconds, derivedSeconds: 30, defrostSeconds: 0, intervals: seconds/30, performanceFactor: az,
});
function profile(): OutdoorResult {
  const from=Date.parse('2026-01-01T00:00:00+01:00')/1000;
  const empty=energy(null,null,0,null);
  return { sourceLimitSeconds:0,from,to:from+7*86400,expectedSeconds:7*86400,temperatureSeconds:7*86400,observedHeatingSeconds:10800,
    unknownStateSeconds:600,systemOutageSeconds:360,standbyKwh:.2,methodVersion:'outdoor-efficiency-v2',timeZone:'Europe/Berlin',
    sources:[{id:'one',electricalSource:'alternative-mqtt',generation:'12345',from,to:from+2*86400},
      {id:'two',electricalSource:'alternative-mqtt',generation:'67890',from:from+2*86400,to:from+3*86400}],
    classed:energy(42,16,10800,null),unclassified:energy(9,3,3600,null),incomplete:{...energy(null,1,1800,null),complete:false,auxiliaryKwh:null},
    bins:[{sourceId:'one',lowerC:0,upperC:2,heatingDays:2,smallSample:true,observedHeatingSeconds:7260,energy:energy(30,10,7200,3),dates:['2026-01-01','2026-01-02']},
      {sourceId:'two',lowerC:0,upperC:2,heatingDays:1,smallSample:true,observedHeatingSeconds:3600,energy:energy(12,6,3600,2),dates:['2026-01-03']}],
    days:Array.from({length:7},(_,i)=>({date:`2026-01-0${i+1}`,from:from+i*86400,to:from+(i+1)*86400,meanTemperatureC:1,temperatureSeconds:86400,
      temperatureIntervals:2880,qualifiedWeather:true,observedHeatingSeconds:i<3?3600:0,unknownStateSeconds:i===0?600:0,systemOutageSeconds:i===0?360:0,
      exclusions:i===0?[{reason:'unknownAuxiliary',seconds:60}]:[],sources:i<3?[{sourceId:i<2?'one':'two',observedHeatingSeconds:3600,classed:energy(i<2?15:12,i<2?5:6,3600,i<2?3:2),unclassified:empty,incomplete:empty}]:[]})),
  };
}
async function openProfile(page: import('./coverage-fixture').Page) {
  await page.addInitScript(()=>localStorage.setItem('heishamon-cockpit.diagnostics.v1','on'));
  await page.goto('/');await page.getByRole('button',{name:'Diagnose - beta',exact:true}).click();
  await page.getByRole('button',{name:'Effizienzanalyse',exact:true}).click();
  await page.getByRole('button',{name:'Außentemperaturvergleich',exact:true}).click();
}

test('outdoor view separates source profiles, measured classes, unknown energy and daily links',async({page},info)=>{
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*',route=>fulfillDiagnostic(route, {json:profile()}));
  await openProfile(page);
  const panel=page.getByRole('region',{name:'Außentemperaturvergleich',exact:true});
  const one=panel.getByRole('region',{name:'Messkonfiguration 1',exact:true});
  const two=panel.getByRole('region',{name:'Messkonfiguration 2',exact:true});
  await expect(one.getByRole('heading',{level:4})).toContainText('Heiz-Arbeitszahl: 3');
  await expect(two.getByRole('heading',{level:4})).toContainText('Heiz-Arbeitszahl: 2');
  await expect(one.getByText(/Kleine Datenbasis – eingeschränkt vergleichbar/)).toBeVisible();
  await expect(panel.getByText(/keine gemeinsame Arbeitszahl/)).toBeVisible();
  await expect(one.getByText('alternative-mqtt:12345',{exact:true})).not.toBeVisible();
  await one.getByText('Technische Details',{exact:true}).click();
  await expect(one.getByText('alternative-mqtt:12345',{exact:true})).toBeVisible();
  await panel.getByText('Bekannte Teilenergie unvollständiger Messungen',{exact:true}).first().click();
  await expect(panel.getByText(/Nur bekannte Komponenten, keine vollständige Bilanz/)).toBeVisible();
  await one.getByText('Zugehörige Heiztage anzeigen',{exact:true}).click();
  if(info.project.name==='mobile')await page.setViewportSize({width:320,height:760});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
  const request=page.waitForRequest(r=>new URL(r.url()).searchParams.get('keys')==='outsideTemperature');
  await one.getByRole('button',{name:'Messwertverlauf öffnen · Außentemperatur',exact:true}).first().click();
  const url=new URL((await request).url());expect(Date.parse(url.searchParams.get('to')!)-Date.parse(url.searchParams.get('from')!)).toBe(86400000);
  await expect(page.getByRole('dialog')).toBeVisible();
});

test('outdoor view selects visible completed days, retries failures and preserves balance view',async({page})=>{
  let first=true;
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*',route=>{if(first){first=false;return fulfillDiagnostic(route, {status:503,json:{errorCode:'outdoor_analysis_timeout'}});}return fulfillDiagnostic(route, {json:profile()});});
  await openProfile(page);await expect(page.getByRole('alert')).toContainText('Temperaturprofil benötigt zu lange');
  await page.getByRole('button',{name:'Neu laden',exact:true}).click();
  await expect(page.getByRole('region',{name:'Messkonfiguration 1',exact:true})).toBeVisible();
  const request=page.waitForRequest(r=>r.url().includes('/api/v1/diagnostics/outdoor-efficiency/stream?'));
  await page.getByRole('button',{name:'Letzte 7 abgeschlossene Tage',exact:true}).click();
  const url=new URL((await request).url());expect(Date.parse(url.searchParams.get('to')!)-Date.parse(url.searchParams.get('from')!)).toBe(7*86400000);
  const balance=page.waitForResponse(r=>r.url().includes('/api/v1/diagnostics/efficiency/stream?'));
  await page.getByRole('button',{name:'Zeitraumbilanz',exact:true}).click();expect((await balance).ok()).toBeTruthy();
});

test('outdoor API rejects malformed dates, future days and more than ninety days',async({request})=>{
  for(const query of ['from=2026-01-01&to=2026-04-02','from=2026-01-02&to=2026-01-01','from=2099-01-01&to=2099-01-02','from=2026-01-01T00:00:00Z&to=2026-01-02','from=2026-02-30&to=2026-03-01']){
    const response=await request.get('/api/v1/diagnostics/outdoor-efficiency?'+query);expect(response.status()).toBe(400);expect((await response.json()).errorCode).toBe('invalid_outdoor_range');
  }
});

function comparison(): OutdoorComparisonResult {
  const a=profile();const b=profile();
  const flow={activeSeconds:7200,unknownActivitySeconds:0,actualSeconds:7200,targetSeconds:6000,pairedSeconds:6000,derivedSeconds:30,
    actualMeanC:34,targetMeanC:33,pairedActualMeanC:34,pairedTargetMeanC:33,differenceK:1,comparisonReady:true,comparisonIssues:[]};
  a.bins=a.bins.map(bin=>({...bin,flow}));b.bins=[{...a.bins[0],sourceId:'other-id',energy:energy(36,10,7200,3.6),flow:{...flow,actualMeanC:32,pairedActualMeanC:32,targetMeanC:31,pairedTargetMeanC:31}}];
  b.sources=[{...a.sources[0],id:'other-id'}];
  b.days=b.days.map(day=>({...day,sources:day.sources.filter(s=>s.sourceId==='one').map(s=>({...s,sourceId:'other-id'}))}));
  return {a,b,sources:[{id:'common',electricalSource:'alternative-mqtt',generation:'12345',aId:'one',bId:'other-id'},
    {id:'separate',electricalSource:'alternative-mqtt',generation:'67890',aId:'two',bId:null}],
    classes:[{lowerC:0,upperC:2,a:a.bins.map(bin=>({bin,meanWeatherC:1,minimumWeatherC:.5,maximumWeatherC:1.5,reasons:['smallSample']})),
      b:b.bins.map(bin=>({bin,meanWeatherC:1.2,minimumWeatherC:1,maximumWeatherC:1.4,reasons:['smallSample']}))}],
    overlapDays:7,differentLengths:false,methodVersion:'outdoor-comparison-v2',standardizations:[]};
}

for (const ready of [true, false]) {
  test(`standardized comparison ${ready ? 'shows symmetric reference values' : 'explains suppressed values'} without mixing sources`, async ({page}, info) => {
    const data = comparison();
    const empty = energy(null, null, 0, null);
    const side = { measured: energy(400, 125, 14400, 3.2), common: energy(400, 125, 14400, 3.2),
      excluded: energy(0, 0, 0, null), unclassified: empty, incomplete: {...empty, complete:false},
      observedHeatingSeconds:14400, heatCoverage:1, electricalCoverage:1,
      standardizedPerformanceFactor: ready ? 8/3 : null, referenceElectricalKwh: ready ? 37.5 : null };
    data.standardizations = [{sourceId:'common', a:side, b:{...side, measured:energy(400,175,14400,16/7)},
      classes:[0,2].map(lowerC=>({lowerC,upperC:lowerC+2,aReasons:[],bReasons:[],referenceWeight:ready?.5:null,eligible:true})),
      reasons:ready?[]:['zeroHeatA'], limitations:['dataGaps','inferredMode'], ready, referenceThermalKwh:100,
      referenceElectricalChangePercent:ready?0:null, methodVersion:'outdoor-standardization-v1'},
      {sourceId:'separate',a:side,b:{...side,measured:empty,common:empty,standardizedPerformanceFactor:null,referenceElectricalKwh:null},
        classes:[],reasons:['sourceMissing'],limitations:[],ready:false,referenceThermalKwh:100,
        referenceElectricalChangePercent:null,methodVersion:'outdoor-standardization-v1'}];
    await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*', route=>fulfillDiagnostic(route,{json:profile()}));
    await page.route('**/api/v1/diagnostics/outdoor-comparison/stream?*', route=>fulfillDiagnostic(route,{json:data}));
    await openProfile(page); await page.getByRole('checkbox',{name:'Zweiten Zeitraum vergleichen'}).check();
    await page.getByRole('button',{name:'Vergleich laden',exact:true}).click();
    const section = page.getByRole('region',{name:'Temperaturstandardisiert',exact:true});
    const common = section.getByRole('article',{name:'Messkonfiguration 1',exact:true});
    const a = common.getByRole('region',{name:'Zeitraum A',exact:true});
    const field = (name:string) => a.getByText(name,{exact:true}).locator('..').locator('dd');
    await expect(field('Gemessene Heiz-AZ')).toHaveText('3,2');
    await expect(field('Temperaturstandardisierte Heiz-AZ')).toHaveText(ready?'2,67':'—');
    await expect(field('Referenzstrom je 100 kWh Wärme')).toHaveText(ready?'37,5 kWh':'— kWh');
    await expect(field('Strom in gemeinsamen tragfähigen Klassen')).toHaveText('125 / 125 kWh · 100 %');
    await expect(common.getByRole('heading',{level:4})).toContainText(ready?'Nahezu gleicher Referenzstrom':'Kein standardisierter Gesamtvergleich möglich');
    await expect(common.getByRole('heading',{level:4})).toContainText(ready?'Nur belegte Abschnitte':'A enthält Klassen mit Stromverbrauch ohne Wärme.');
    await expect(section.getByRole('article',{name:'Messkonfiguration 2',exact:true})).toContainText('Diese Stromquelle ist nur in einem Zeitraum vorhanden.');
    await common.getByText('Gemeinsame Temperaturklassen und Referenzgewichte',{exact:true}).click();
    await expect(common.getByText('Referenz-Wärmeanteil: '+(ready?'50 %':'—'),{exact:true})).toHaveCount(2);
    await expect(section).toContainText('keine gemessenen Energiemengen oder nachgewiesenen Einsparungen');
    if(info.project.name==='mobile')await page.setViewportSize({width:320,height:760});
    expect(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  });
}

test('outdoor comparison selects semantic sources and presents paired flow coverage without mobile overflow',async({page},info)=>{
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*',route=>fulfillDiagnostic(route, {json:profile()}));
  await page.route('**/api/v1/diagnostics/outdoor-comparison/stream?*',route=>fulfillDiagnostic(route, {json:comparison()}));
  await openProfile(page);await page.getByRole('checkbox',{name:'Zweiten Zeitraum vergleichen'}).check();
  await page.getByRole('button',{name:'Vergleich laden',exact:true}).click();
  const panel=page.getByRole('region',{name:'Vergleich zweier Zeiträume',exact:true});
  await expect(panel.getByText('Bitte je Zeitraum eine Messkonfiguration auswählen. Weitere Quellen bleiben unten einsehbar.')).toBeVisible();
  await panel.getByRole('combobox',{name:'Messkonfiguration A',exact:true}).selectOption('common');
  await expect(panel.getByText(/Gleiche aufgezeichnete Messkonfiguration;/)).toBeVisible();
  await expect(panel.getByText(/Unterschied der gepaarten Vorlaufmittel B/)).toContainText('Ist -2 K, Soll -2 K');
  await expect(panel.getByText(/Die Zeiträume teilen 7 Tage/)).toBeVisible();
  await expect(panel.getByText('alternative-mqtt:12345',{exact:true}).first()).not.toBeVisible();
  if(info.project.name==='mobile')await page.setViewportSize({width:320,height:760});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
  await panel.getByRole('combobox',{name:'Messkonfiguration A',exact:true}).selectOption('separate');
  await expect(panel.getByText(/Unterschiedliche Messkonfigurationen – AZ-Werte getrennt lesen/)).toBeVisible();
  await expect(panel.getByText(/Unterschied der gepaarten Vorlaufmittel B/)).not.toBeVisible();
});

test('outdoor comparison validates both windows and never substitutes energy for an empty period',async({request})=>{
  const url='/api/v1/diagnostics/outdoor-comparison?fromA=2026-01-01&toA=2026-01-08&fromB=2026-01-08&toB=';
  const invalid=await request.get(url+'2026-04-10');expect(invalid.status()).toBe(400);
  const response=await request.get(url+'2026-01-15');expect(response.ok()).toBeTruthy();
  const data=await response.json();expect(data.methodVersion).toBe('outdoor-comparison-v2');
  expect(data.a.days).toHaveLength(7);expect(data.b.days).toHaveLength(7);expect(data.overlapDays).toBe(0);
  expect(data.classes).toEqual([]);expect(data.a.classed.thermalKwh).toBeNull();
});

test('outdoor comparison retries as a whole after timeout and retains explicit applied dates',async({page})=>{
  let calls=0;
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*',route=>fulfillDiagnostic(route, {json:profile()}));
  await page.route('**/api/v1/diagnostics/outdoor-comparison/stream?*',route=>++calls===1?fulfillDiagnostic(route, {status:503,json:{errorCode:'outdoor_comparison_timeout'}}):fulfillDiagnostic(route, {json:comparison()}));
  await openProfile(page);await page.getByRole('checkbox',{name:'Zweiten Zeitraum vergleichen'}).check();
  await page.getByRole('button',{name:'Vergleich laden',exact:true}).click();await expect(page.getByRole('alert')).toContainText('Zeiträume verkürzen');
  await page.getByRole('button',{name:'Neu laden',exact:true}).click();
  await expect(page.getByText('Identische Zeiträume',{exact:true})).toBeVisible();
  await expect(page.getByRole('alert')).not.toBeVisible();
});

test('outdoor comparison exposes a source-limit restriction directly in the period summary',async({page})=>{
  const data=comparison();data.b.sourceLimitSeconds=1093260;data.b.days[0].exclusions=[{reason:'sourceLimit',seconds:1093260}];
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*',route=>fulfillDiagnostic(route, {json:profile()}));
  await page.route('**/api/v1/diagnostics/outdoor-comparison/stream?*',route=>fulfillDiagnostic(route, {json:data}));
  await openProfile(page);await page.getByRole('checkbox',{name:'Zweiten Zeitraum vergleichen'}).check();
  await page.getByRole('button',{name:'Vergleich laden',exact:true}).click();
  await expect(page.getByRole('alert')).toContainText('Unvollständige Heizbilanz');
  await expect(page.getByRole('alert')).toContainText('303:41:00');
  await expect(page.getByRole('alert')).toContainText('nur Teilmengen des Zeitraums');
  await expect(page.getByRole('alert')).toContainText('keine gemessene Verdichterlaufzeit');
});

for (const scenario of ['unknownActivity','flowTooShort','flowCoverage','noActiveHeating'] as const) {
  test(`outdoor comparison explains ${scenario} with the actual duration or coverage`,async({page})=>{
    const data=comparison();const o=data.classes[0].a[0];const flow=o.bin.flow!;
    o.reasons=[scenario];o.bin.smallSample=false;o.bin.heatingDays=7;flow.comparisonReady=false;flow.comparisonIssues=[scenario];
    Object.assign(flow,scenario==='unknownActivity'?{unknownActivitySeconds:30,actualSeconds:7200,targetSeconds:7200,pairedSeconds:7200}:
      scenario==='flowTooShort'?{activeSeconds:2070,actualSeconds:2070,targetSeconds:2070,pairedSeconds:2070}:
      scenario==='flowCoverage'?{pairedSeconds:4000}:
      {activeSeconds:0,actualSeconds:0,targetSeconds:0,pairedSeconds:0,actualMeanC:null,targetMeanC:null,pairedActualMeanC:null,pairedTargetMeanC:null,differenceK:null});
    await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*',route=>fulfillDiagnostic(route, {json:profile()}));
    await page.route('**/api/v1/diagnostics/outdoor-comparison/stream?*',route=>fulfillDiagnostic(route, {json:data}));
    await openProfile(page);await page.getByRole('checkbox',{name:'Zweiten Zeitraum vergleichen'}).check();
    await page.getByRole('button',{name:'Vergleich laden',exact:true}).click();
    const panel=page.getByRole('region',{name:'Vergleich zweier Zeiträume',exact:true});
    await panel.getByRole('combobox',{name:'Messkonfiguration A',exact:true}).selectOption('common');
    const card=panel.locator('article.outdoor-bin:visible').first();
    const text=await card.innerText();expect(text).not.toContain('Vorlaufkontext lückenhaft');
    if(scenario==='unknownActivity'){expect(text).toContain('Aktiver Heizbetrieb für 00:00:30 nicht belegbar');expect(text).toContain('100 %');expect(text).not.toContain('Vorlaufvergleich erst ab 01:00:00');}
    if(scenario==='flowTooShort'){expect(text).toContain('Vorlaufvergleich erst ab 01:00:00 gemeinsamer Messzeit; vorhanden: 00:34:30');expect(text).toContain('100 %');expect(text).not.toContain('Gemeinsame Vorlaufdaten decken');}
    if(scenario==='flowCoverage')expect(text).toContain('Gemeinsame Vorlaufdaten decken 55,5 %');
    if(scenario==='noActiveHeating'){expect(text).toContain('Kein belegter aktiver Heizbetrieb für Vorlaufkontext.');expect(text).not.toContain('Kein gültiger Vorlaufwert');}
    await expect(card.getByText(/Unterschied der gepaarten Vorlaufmittel B/)).not.toBeVisible();
  });
}


test('all configurations are paged without changing complete energy totals', async ({page}) => {
  const data = profile(); data.analysisComplete = true;
  data.sources = Array.from({length: 66}, (_, i) => ({...data.sources[0], id: `source-${i+1}`, generation: String(i+1)}));
  data.bins = []; data.days = [];
  data.sources[64].provenance = { profile: {id:'legacy-test',method:'shelly-import-slot-v1',channels:'C/A'},
    sessions: [{generation:'old-one',from:data.from,to:data.from+30},{generation:'old-two',from:data.from+30,to:data.from+60}] };
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*', route => fulfillDiagnostic(route, {json:data}));
  await openProfile(page);
  const panel = page.getByRole('region',{name:'Außentemperaturvergleich',exact:true});
  await expect(panel.getByText('Alle vorhandenen Messdaten verarbeitet. Fehlende Messwerte bleiben ausgeschlossen.')).toBeVisible();
  await expect(panel.locator('.outdoor-source')).toHaveCount(64);
  await panel.getByText('Vollständig gemessene Klassenenergien',{exact:true}).click();
  await expect(panel.getByText('42 kWh',{exact:true})).toBeVisible();
  await panel.getByRole('button',{name:'Nächste Seite',exact:true}).click();
  await expect(panel.locator('.outdoor-source')).toHaveCount(2);
  const source = panel.getByRole('region',{name:'Messkonfiguration 65',exact:true});
  await expect(source).toBeVisible(); await expect(source.getByText('2 belegte Messsitzungen')).toBeVisible();
  await expect(panel.getByText('42 kWh',{exact:true})).toBeVisible();
  await expect(panel.getByRole('button',{name:'Nächste Seite',exact:true})).toBeDisabled();
  await panel.getByRole('button',{name:'Vorherige Seite',exact:true}).click();
  await expect(panel.locator('.outdoor-source')).toHaveCount(64);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
});


test('verified historical sessions have their own bounded evidence pages', async ({page}) => {
  const data = profile();
  data.sources[0].provenance = { profile: {id:'legacy-test',method:'shelly-import-slot-v1',channels:'C/A'},
    sessions: Array.from({length: 66}, (_, i) => ({generation:`epoch-${i+1}`,from:data.from+i*30,to:data.from+(i+1)*30})) };
  await page.route('**/api/v1/diagnostics/outdoor-efficiency/stream?*', route => fulfillDiagnostic(route, {json:data}));
  await openProfile(page);
  const source = page.getByRole('region',{name:'Messkonfiguration 1',exact:true});
  await expect(source.getByText('66 belegte Messsitzungen')).toBeVisible();
  await source.getByText('Herkunft und Messsitzungen',{exact:true}).click();
  const pager = source.getByRole('group',{name:'Messsitzungen blättern',exact:true});
  await expect(pager).toContainText('Messsitzungen 1–64 von 66');
  await expect(source.getByText(/^epoch-65 ·/)).toHaveCount(0);
  await pager.getByRole('button',{name:'Nächste Seite',exact:true}).click();
  await expect(pager).toContainText('Messsitzungen 65–66 von 66');
  await expect(source.getByText(/^epoch-65 ·/)).toBeVisible();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
});


for (const comparisonView of [false, true]) {
  test(`outdoor ${comparisonView ? 'comparison' : 'profile'} cancels live work and can retry`, async ({page}) => {
    await page.addInitScript(({comparisonView}) => {
      const original = window.fetch;
      window.fetch = async (...args) => {
        const path = comparisonView ? '/diagnostics/outdoor-comparison/stream?' : '/diagnostics/outdoor-efficiency/stream?';
        if (String(args[0]).includes(path)) {
          const signal = args[1]?.signal;
          return new Response(new ReadableStream({ start(controller) {
            controller.enqueue(new TextEncoder().encode(JSON.stringify({type:'progress',progress:{completedDays:5,totalDays:90,stage:'processing'}})+'\n'));
            signal?.addEventListener('abort',()=>controller.error(new DOMException('Aborted','AbortError')));
          } }),{headers:{'Content-Type':'application/x-ndjson'}});
        }
        return original(...args);
      };
    },{comparisonView});
    await openProfile(page);
    if (comparisonView) {
      await page.getByRole('checkbox',{name:'Zweiten Zeitraum vergleichen'}).check();
      await page.getByRole('button',{name:'Vergleich laden',exact:true}).click();
    } else await page.getByRole('button',{name:'Letzte 90 abgeschlossene Tage',exact:true}).click();
    await expect(page.getByText('Zeitabschnitte verarbeitet: 5 von 90.')).toBeVisible();
    await page.getByRole('button',{name:'Berechnung abbrechen'}).click();
    await expect(page.getByText('Berechnung abgebrochen. Es wird kein Teilergebnis angezeigt.')).toBeVisible();
    await page.getByRole('button',{name:'Neu laden',exact:true}).click();
    await expect(page.getByRole('button',{name:'Berechnung abbrechen'})).toBeVisible();
  });
}
