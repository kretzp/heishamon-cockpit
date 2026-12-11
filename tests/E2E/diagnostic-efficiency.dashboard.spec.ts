import { fulfillDiagnostic } from './diagnostic-stream-fixture';
import { test, expect } from './coverage-fixture';

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
});

test('diagnostic efficiency uses the real read-only simulator API and validates the period', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  const response = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/efficiency/stream?'));
  await page.getByRole('button', { name: 'Effizienzanalyse', exact: true }).click();
  const result = await response;
  expect(result.ok()).toBeTruthy();
  const data = (await result.text()).trim().split('\n').map(line => JSON.parse(line)).find(frame => frame.type === 'result').result;
  expect(data.modes.map((mode: { mode: string }) => mode.mode)).toEqual(['heat', 'dhw']);
  await expect(page.getByRole('region', { name: 'Heizen', exact: true })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Warmwasser', exact: true })).toBeVisible();
  await expect(page.getByText(/Wie Wärmewacht: AZ je Betriebsart/)).toBeVisible();
  const bad = await page.request.get('/api/v1/diagnostics/efficiency?from=2026-01-01T00:00:00Z&to=2026-04-03T00:00:00Z');
  expect(bad.status()).toBe(400);
  expect((await bad.json()).errorCode).toBe('invalid_efficiency_range');
  const request = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/efficiency/stream?'));
  await page.getByRole('button', { name: 'Letzte 30 Tage', exact: true }).click();
  expect((await request).ok()).toBeTruthy();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

for (const state of ['available', 'mixedSources', 'noData'] as const) {
  test(`efficiency explains separate energy sums and ${state} evidence`, async ({ page }) => {
    await page.route('**/api/v1/diagnostics/efficiency/stream?*', route => {
      const url = new URL(route.request().url());
      const from = Date.parse(url.searchParams.get('from')!) / 1000;
      const to = Date.parse(url.searchParams.get('to')!) / 1000;
      const heat = { mode: 'heat', electricalKwh: 7, thermalKwh: 15, performanceFactor: 15 / 7,
        runningElectricalKwh: 6, standbyElectricalKwh: 0.2, auxiliaryElectricalKwh: 1, defrostElectricalKwh: 0.1, unmeasuredAuxiliarySeconds: 0, multipleSources: false, validSeconds: 3600, observedSeconds: 3600, status: 'available' };
      const dhw = { mode: 'dhw', electricalKwh: 1, thermalKwh: 3, performanceFactor: 3,
        runningElectricalKwh: 1, standbyElectricalKwh: 0, auxiliaryElectricalKwh: 0, defrostElectricalKwh: 0, unmeasuredAuxiliarySeconds: 0, multipleSources: false, validSeconds: 1200, observedSeconds: 1200, status: 'available' };
      const modes = [heat, dhw].map(mode => state !== 'noData' ? { ...mode, multipleSources: state === 'mixedSources', status: state === 'mixedSources' ? state : mode.status, performanceFactor: state === 'mixedSources' ? null : mode.performanceFactor } : { ...mode, status: state,
        electricalKwh: null, thermalKwh: null, performanceFactor: null, runningElectricalKwh: null, standbyElectricalKwh: null, auxiliaryElectricalKwh: null, defrostElectricalKwh: null, validSeconds: 0 });
      return fulfillDiagnostic(route, { json: {
        from, to, expectedSeconds: to - from, validSeconds: state === 'noData' ? 0 : 4800,
        methodVersion: 'waermewacht-energy-v2', minimumElectricalKwh: 0.5, modes, combined: state === 'noData' ? { ...modes[0], mode: 'combined' } : { ...heat, mode: 'combined', electricalKwh: 8.2, thermalKwh: 18, multipleSources: state === 'mixedSources', status: state === 'mixedSources' ? state : 'available', performanceFactor: state === 'mixedSources' ? null : 18 / 8.2 },
        sources: state === 'noData' ? [] : [
          { electricalSource: 'heishamon-extra', generation: 'legacy', from, to: from + 4800, modes: [heat, dhw] },
          ...(state === 'mixedSources' ? [{ electricalSource: 'alternative-mqtt', generation: '2', from: from + 4800, to, modes: [{ ...heat, electricalKwh: 3, performanceFactor: 5 }, { ...dhw, electricalKwh: .2, thermalKwh: .6, performanceFactor: null, status: 'insufficientEnergy' }] }] : []),
        ],
        exclusions: [{ reason: state === 'mixedSources' ? 'sourceChange' : 'dataGap', seconds: to - from - (state === 'noData' ? 0 : 4800) }],
      } });
    });
    await page.goto('/');
    await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
    await page.getByRole('button', { name: 'Effizienzanalyse', exact: true }).click();
    const heat = page.getByRole('region', { name: 'Heizen', exact: true });
    const dhw = page.getByRole('region', { name: 'Warmwasser', exact: true });
    if (state !== 'noData') {
      await expect(heat.locator('.diagnostics-az')).toHaveText(state === 'mixedSources' ? '—' : '2,14');
      await expect(dhw.locator('.diagnostics-az')).toHaveText(state === 'mixedSources' ? '—' : '3');
      await expect(heat.getByText('15 kWh', { exact: true })).toBeVisible();
      await expect(heat.getByText('7 kWh', { exact: true })).toBeVisible();
    } else {
      await expect(page.getByRole('region', { name: 'Arbeitszahlen je Messkonfiguration', exact: true })).toHaveCount(0);
      await expect(heat.locator('.diagnostics-az')).toHaveText('—');
      await expect(dhw.locator('.diagnostics-az')).toHaveText('—');
      await expect(heat.getByText(state === 'noData' ? 'Nicht beurteilbar' : 'Getrennte Quellen: siehe Einzelwerte', { exact: true })).toBeVisible();
    }
    if (state === 'available') {
      await expect(page.getByRole('region', { name: 'Messkonfiguration 1 · Heizen', exact: true }).locator('.diagnostics-az')).toHaveText('2,14');
      await expect(page.getByText(/Keine gemeinsame AZ:/)).toHaveCount(0);
    }
    await expect(page.getByRole('region', { name: 'Gesamtbilanz mit Bereitschaft' }).locator('.diagnostics-az')).toHaveText(state === 'noData' || state === 'mixedSources' ? '—' : '2,2');
    await page.getByText('Technische Details', { exact: true }).last().click();
    await expect(page.getByText('Methode: waermewacht-energy-v2.', { exact: true })).toBeVisible();
    await expect(page.getByText(/Keine zusätzliche 200-W-, 120-s- oder 60-s-COP-Grenze/)).toBeVisible();
    if (state === 'mixedSources') {
      const sources = page.getByRole('region', { name: 'Arbeitszahlen je Messkonfiguration', exact: true });
      await expect(sources.getByText(/Keine gemeinsame AZ:/)).toBeVisible();
      const first = sources.getByRole('region', { name: 'Messkonfiguration 1', exact: true });
      const second = sources.getByRole('region', { name: 'Messkonfiguration 2', exact: true });
      await expect(first.getByRole('region', { name: 'Messkonfiguration 1 · Heizen', exact: true }).locator('.diagnostics-az')).toHaveText('2,14');
      await expect(second.getByRole('region', { name: 'Messkonfiguration 2 · Heizen', exact: true }).locator('.diagnostics-az')).toHaveText('5');
      await expect(second.getByRole('region', { name: 'Messkonfiguration 2 · Warmwasser', exact: true }).locator('.diagnostics-az')).toHaveText('—');
      await expect(second.getByText(/Eine AZ erscheint ab 0,5 kWh/)).toBeVisible();
      await expect(second.getByRole('heading', { name: /Externer Wärmepumpen-Stromzähler/ })).toBeVisible();
      await second.getByText('Energiedetails dieser Messkonfiguration', { exact: true }).click();
      await expect(second.getByText('15 kWh', {exact:true})).toBeVisible();
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  });
}


test('ninety-day calculation shows progress, can be cancelled and retried', async ({page}) => {
  // Use an open response stream in the browser so cancel exercises its reader.
  await page.addInitScript(() => {
    const original = window.fetch;
    window.fetch = async (...args) => {
      if (String(args[0]).includes('/diagnostics/efficiency/stream?')) {
        const signal = args[1]?.signal;
        return new Response(new ReadableStream({ start(controller) {
          controller.enqueue(new TextEncoder().encode(JSON.stringify({type:'progress',progress:{completedDays:5,totalDays:90,stage:'processing'}})+'\n'));
          signal?.addEventListener('abort',()=>controller.error(new DOMException('Aborted','AbortError')));
        } }), {headers:{'Content-Type':'application/x-ndjson'}});
      }
      return original(...args);
    };
  });
  await page.goto('/');
  await page.getByRole('button',{name:'Diagnose - beta',exact:true}).click();
  await page.getByRole('button',{name:'Effizienzanalyse',exact:true}).click();
  await page.getByRole('button',{name:'Letzte 90 Tage',exact:true}).click();
  await expect(page.getByRole('progressbar',{name:'Fortschritt der Berechnung'})).toHaveAttribute('value','5');
  await expect(page.getByText('Zeitabschnitte verarbeitet: 5 von 90.')).toBeVisible();
  await page.getByRole('button',{name:'Berechnung abbrechen'}).click();
  await expect(page.getByText('Berechnung abgebrochen. Es wird kein Teilergebnis angezeigt.')).toBeVisible();
  await expect(page.getByRole('region',{name:'Heizen',exact:true})).toHaveCount(0);
  await page.getByRole('button',{name:'Neu laden',exact:true}).click();
  await expect(page.getByRole('button',{name:'Berechnung abbrechen'})).toBeVisible();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
});
