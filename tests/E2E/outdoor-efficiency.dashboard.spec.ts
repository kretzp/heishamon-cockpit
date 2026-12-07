import { test, expect } from './coverage-fixture';

test('outdoor profile accepts one bounded calendar period and exposes no invented energy', async ({ request }) => {
  const response = await request.get('/api/v1/diagnostics/outdoor-efficiency?from=2026-01-01&to=2026-01-08');
  expect(response.ok()).toBeTruthy();
  const data = await response.json(); expect(data.methodVersion).toBe('outdoor-efficiency-v1');
  expect(data.days).toHaveLength(7); expect(data.timeZone).toBe('Europe/Berlin');
  expect(data.bins).toHaveLength(0);
});
import type { OutdoorEnergy, OutdoorResult } from '../../web/src/outdoorTypes';

const energy = (heat: number | null, input: number | null, seconds: number, az: number | null): OutdoorEnergy => ({
  complete: true, thermalKwh: heat, electricalKwh: input, auxiliaryKwh: input === null ? null : 0,
  standbyKwh: 0, defrostKwh: 0, seconds, derivedSeconds: 30, defrostSeconds: 0, intervals: seconds/30, performanceFactor: az,
});
function profile(): OutdoorResult {
  const from=Date.parse('2026-01-01T00:00:00+01:00')/1000;
  const empty=energy(null,null,0,null);
  return { from,to:from+7*86400,expectedSeconds:7*86400,temperatureSeconds:7*86400,observedHeatingSeconds:10800,
    unknownStateSeconds:600,systemOutageSeconds:360,standbyKwh:.2,methodVersion:'outdoor-efficiency-v1',timeZone:'Europe/Berlin',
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
  await page.goto('/');await page.getByRole('button',{name:'Diagnose',exact:true}).click();
  await page.getByRole('button',{name:'Effizienzanalyse',exact:true}).click();
  await page.getByRole('button',{name:'Außentemperaturvergleich',exact:true}).click();
}

test('outdoor view separates source profiles, measured classes, unknown energy and daily links',async({page},info)=>{
  await page.route('**/api/v1/diagnostics/outdoor-efficiency?*',route=>route.fulfill({json:profile()}));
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
  await page.route('**/api/v1/diagnostics/outdoor-efficiency?*',route=>{if(first){first=false;return route.fulfill({status:503,json:{errorCode:'outdoor_analysis_timeout'}});}return route.fulfill({json:profile()});});
  await openProfile(page);await expect(page.getByRole('alert')).toContainText('Temperaturprofil benötigt zu lange');
  await page.getByRole('button',{name:'Neu laden',exact:true}).click();
  await expect(page.getByRole('region',{name:'Messkonfiguration 1',exact:true})).toBeVisible();
  const request=page.waitForRequest(r=>r.url().includes('/api/v1/diagnostics/outdoor-efficiency?'));
  await page.getByRole('button',{name:'Letzte 7 abgeschlossene Tage',exact:true}).click();
  const url=new URL((await request).url());expect(Date.parse(url.searchParams.get('to')!)-Date.parse(url.searchParams.get('from')!)).toBe(7*86400000);
  const balance=page.waitForResponse(r=>r.url().includes('/api/v1/diagnostics/efficiency?'));
  await page.getByRole('button',{name:'Zeitraumbilanz',exact:true}).click();expect((await balance).ok()).toBeTruthy();
});

test('outdoor API rejects malformed dates, future days and more than thirty days',async({request})=>{
  for(const query of ['from=2026-01-01&to=2026-02-01','from=2026-01-02&to=2026-01-01','from=2099-01-01&to=2099-01-02','from=2026-01-01T00:00:00Z&to=2026-01-02','from=2026-02-30&to=2026-03-01']){
    const response=await request.get('/api/v1/diagnostics/outdoor-efficiency?'+query);expect(response.status()).toBe(400);expect((await response.json()).errorCode).toBe('invalid_outdoor_range');
  }
});
