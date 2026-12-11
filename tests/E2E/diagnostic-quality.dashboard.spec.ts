import { fulfillDiagnostic } from './diagnostic-stream-fixture';
import { test, expect } from './coverage-fixture';

test('diagnostics separates runtime provenance and exposes partial AZ coverage', async ({ page }, info) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/cycles?*', route => {
    const url = new URL(route.request().url());
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    return route.fulfill({ json: {
      starts: 1, heatingStarts: 1, hotWaterStarts: 0, coolingStarts: 0, defrostStarts: 0, otherStarts: 0,
      runSeconds: 3600, heatingSeconds: 3000, hotWaterSeconds: 600, coolingSeconds: 0, defrostRunSeconds: 0, otherRunSeconds: 0,
      measuredRuntimeSeconds: 3000, derivedRuntimeSeconds: 600, derivedHeatingSeconds: 300, derivedHotWaterSeconds: 300,
      derivedCoolingSeconds: 0, derivedDefrostSeconds: 0, derivedOtherSeconds: 0, systemOutageSeconds: 43200,
      unknownCompressorSeconds: 43200, unknownDefrostSeconds: 43200, unknownOperatingSeconds: 0,
      completeRuns: 1, completeRunSeconds: 3600, shortestRunSeconds: 3600, longestRunSeconds: 3600,
      shortestPauseSeconds: null, defrosts: 0, defrostSeconds: 0, recentRuns: [], timelineTruncated: false,
      shortCycling: { minimumRunSeconds: 600, eligibleRuns: 1, shortRuns: 0, coveredSeconds: 43200, expectedSeconds: 86400,
        hasIncompleteRuns: true, status: 'partialData', reasonCode: 'incompleteCoverage', ruleId: 'compressor-short-runs', methodVersion: '3' },
      timeline: ['heatChannel', 'sameMode', 'followingMode', 'defrostTransition'].map((assignmentBasis, i) => ({
        from: to - 300 + i * 30, to: to - 270 + i * 30, phase: 'heating', originalPhase: 'unknown', derived: true, assignmentBasis,
      })),
    } });
  });
  await page.route('**/api/v1/diagnostics/efficiency/stream?*', route => {
    const url = new URL(route.request().url());
    const from = Date.parse(url.searchParams.get('from')!) / 1000;
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    const mode = { electricalKwh: 7, thermalKwh: 21, performanceFactor: 3, validSeconds: 21600, observedSeconds: 21600,
      status: 'available', runningElectricalKwh: 7, standbyElectricalKwh: 0, auxiliaryElectricalKwh: 0,
      defrostElectricalKwh: 0, unmeasuredAuxiliarySeconds: 0, multipleSources: false, derivedModeSeconds: 300 };
    return fulfillDiagnostic(route, { json: { from, to, expectedSeconds: to - from, validSeconds: (to - from) / 2,
      minimumElectricalKwh: 0.5, methodVersion: 'waermewacht-energy-v3',
      modes: [{ ...mode, mode: 'heat' }, { ...mode, mode: 'dhw' }],
      combined: { ...mode, mode: 'combined', validSeconds: 43200, observedSeconds: 43200 }, sources: [],
      exclusions: [{ reason: 'dataGap', seconds: (to - from) / 2 }],
    } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  const quality = page.getByRole('region', { name: 'Datenbasis der Laufzeiten', exact: true });
  await expect(quality.locator('dl').getByText('00:50:00', { exact: true })).toBeVisible();
  await expect(quality.getByText('12:00:00', { exact: true })).toBeVisible();
  const heat = quality.getByRole('row', { name: 'Heizen 00:45:00 00:05:00 00:50:00' });
  await expect(heat).toBeVisible();
  await expect(quality.getByRole('row', { name: 'Warmwasser 00:05:00 00:05:00 00:10:00' })).toBeVisible();
  const tableRegion = quality.getByRole('region', { name: 'Laufzeiten nach Betriebsart' });
  if (info.project.name === 'mobile') {
    await page.setViewportSize({ width: 320, height: 760 });
    await expect(heat.getByText('Gemessen', { exact: true })).toBeVisible();
    await expect(heat.getByText('Abgeleitet', { exact: true })).toBeVisible();
    await expect(heat.getByText('Gesamt', { exact: true })).toBeVisible();
  }
  expect(await tableRegion.evaluate(region => {
    const bounds = region.getBoundingClientRect();
    return region.scrollWidth <= region.clientWidth && [...region.querySelectorAll('tbody th, tbody td')].every(cell => {
      const rect = cell.getBoundingClientRect();
      return rect.left >= bounds.left - 1 && rect.right <= bounds.right + 1;
    });
  })).toBeTruthy();
  await quality.screenshot({ path: `../artifacts/mobile-runtime-${info.project.name}.png` });
  await expect(page.getByText('Abgeleitet aus eindeutigem Wärmekanal · Betriebsart unbekannt', { exact: true })).toBeVisible();
  await expect(page.getByText('Abgeleitet: gleiche Betriebsart davor und danach · Betriebsart unbekannt', { exact: true })).toBeVisible();
  await expect(page.getByText('Abgeleitet: nachfolgende Betriebsart · Betriebsart unbekannt', { exact: true })).toBeVisible();
  await expect(page.getByText('Abgeleitet: andere Betriebsart neben Abtauen · Betriebsart unbekannt', { exact: true })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.getByRole('button', { name: 'Effizienzanalyse', exact: true }).click();
  const card = page.getByRole('region', { name: 'Heizen', exact: true });
  await expect(card.locator('.diagnostics-az')).toHaveText('3');
  await expect(card.getByText('Auswertbare Zeit im gewählten Zeitraum: 50 %.', { exact: true })).toBeVisible();
  await expect(card.getByText('Gültige Energiepaare im zugeordneten Betrieb: 100 %.', { exact: true })).toBeVisible();
  await expect(card.getByText('Teilbilanz – keine vollständige Zeitraumbilanz', { exact: true })).toBeVisible();
  await expect(card.getByText('Gewählter Zeitraum vollständig erfasst', { exact: true })).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});
