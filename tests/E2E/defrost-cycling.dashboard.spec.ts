import { test, expect } from './coverage-fixture';

test('defrost starts remain visible while their short runs are excluded', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/cycles?*', route => {
    const url = new URL(route.request().url());
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    const from = Date.parse(url.searchParams.get('from')!) / 1000;
    return route.fulfill({ json: {
      starts: 2, heatingStarts: 1, hotWaterStarts: 0, coolingStarts: 0, defrostStarts: 1, otherStarts: 0,
      runSeconds: 960, heatingSeconds: 900, hotWaterSeconds: 0, coolingSeconds: 0, defrostRunSeconds: 60, otherRunSeconds: 0,
      measuredRuntimeSeconds: 960, derivedRuntimeSeconds: 0, systemOutageSeconds: 0,
      unknownCompressorSeconds: 0, unknownDefrostSeconds: 0, unknownOperatingSeconds: 0,
      completeRuns: 2, completeRunSeconds: 960, shortestRunSeconds: 60, longestRunSeconds: 900,
      shortestPauseSeconds: 810, defrosts: 1, defrostSeconds: 60, timelineTruncated: false,
      recentRuns: [
        {from:to-1800,to:to-900,kind:'heating',heatingSeconds:900,counted:true,uncertain:false,defrostRelatedStart:false},
        {from:to-90,to:to-30,kind:'defrost',defrostSeconds:60,counted:true,uncertain:false,defrostRelatedStart:true,short:false,critical:false},
      ],
      timeline: [{from:to-1800,to:to-900,phase:'heating'},{from:to-90,to:to-30,phase:'defrost'}],
      shortCycling: {minimumRunSeconds:600,eligibleRuns:1,shortRuns:0,criticalRuns:0,assessmentCriticalRuns:0,maxStartsPerHour:1,
        excludedDefrostRuns:1,evaluatedStarts:1,coveredSeconds:to-from,expectedSeconds:to-from,
        hasIncompleteRuns:false,status:'noShortRuns',reasonCode:'noShortRuns',ruleId:'compressor-short-runs',methodVersion:'4'},
    }});
  });
  await page.goto('/');
  await page.getByRole('button',{name:'Diagnose - beta',exact:true}).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  const metrics = page.locator('.diagnostics-metrics > div');
  await expect(metrics.filter({has:page.getByText('Beobachtete Verdichterstarts',{exact:true})}).locator('dd').first()).toHaveText('2');
  await expect(metrics.filter({has:page.getByText('Abtaubedingte Verdichterstarts',{exact:true})}).locator('dd').first()).toHaveText('1');
  const finding=page.getByRole('region',{name:'Taktbewertung'});
  await expect(finding.getByText('0 von 1 bewertbaren abgeschlossenen Verdichterläufen waren kürzer als 10 Minuten.',{exact:true})).toBeVisible();
  await expect(finding.getByText('Abgeschlossene Läufe mit abtaubedingtem Start: 1. Von der Kurztaktbewertung ausgenommen.',{exact:true})).toBeVisible();
  await expect(finding.getByText('Warnprüfung der letzten 24 Stunden ohne Abtaustarts: 0 kritisch kurze Läufe, maximal 1 Starts innerhalb einer Stunde.',{exact:true})).toBeVisible();
  await page.getByText('Abgeschlossene Läufe im Detail',{exact:true}).click();
  const defrost=page.locator('.diagnostics-runs > li').filter({hasText:'Abtaulauf'});
  await expect(defrost.getByText('Abtaubedingter Start – von der Kurztaktbewertung ausgeschlossen',{exact:true})).toBeVisible();
  await expect(defrost.getByText('Unter Mindestlaufzeit',{exact:true})).toHaveCount(0);
  await expect(defrost).toContainText('00:01:00');
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
});
