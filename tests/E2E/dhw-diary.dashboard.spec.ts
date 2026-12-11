import { test, expect } from './coverage-fixture';

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
});

test('DHW diary uses the read-only simulator API and validates bounded periods', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  const pending = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/dhw?'));
  await page.getByRole('button', { name: 'Warmwasser-Ladetagebuch', exact: true }).click();
  const response = await pending;
  expect(response.ok()).toBeTruthy();
  expect((await response.json()).methodVersion).toBe('dhw-charges-v1');
  await expect(page.getByRole('heading', { name: 'Warmwasser-Ladetagebuch', exact: true })).toBeVisible();
  const bad = await page.request.get('/api/v1/diagnostics/dhw?from=2026-01-01T00:00:00Z&to=2026-02-02T00:00:00Z');
  expect(bad.status()).toBe(400);
  expect((await bad.json()).errorCode).toBe('invalid_dhw_range');
  const fractional = await page.request.get('/api/v1/diagnostics/dhw?from=2026-01-01T00:00:00.001Z&to=2026-01-01T01:00:00Z');
  expect(fractional.status()).toBe(400);
  const next = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/dhw?'));
  await page.getByRole('button', { name: 'Letzte 30 Tage', exact: true }).click();
  expect((await next).ok()).toBeTruthy();
});

test('DHW diary explains complete and partial charges without inventing heater or temperatures', async ({ page }, info) => {
  await page.route('**/api/v1/diagnostics/dhw?*', route => {
    const url = new URL(route.request().url());
    const from = Date.parse(url.searchParams.get('from')!) / 1000;
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    const energy = { electricalKwh: 0.8, thermalKwh: 2.4, performanceFactor: 3, validSeconds: 1200,
      runningElectricalKwh: 0.7, auxiliaryElectricalKwh: 0.1, defrostElectricalKwh: 0.05,
      unmeasuredAuxiliarySeconds: 0, derivedModeSeconds: 0 };
    const complete = { from: to - 3600, to: to - 2400, durationSeconds: 1200, knownSeconds: 1200,
      startObserved: true, endObserved: true, leftClipped: false, rightClipped: false, hasGap: false,
      status: 'complete', kind: 'sterilization', sterilizationEvidence: 'reported', heaterReported: true,
      startTemperatureC: 40, endTemperatureC: 48, maximumTemperatureC: 49, temperatureRiseK: 9,
      energy, sources: ['alternative-mqtt:1'] };
    const partial = { ...complete, from: to - 1800, to, durationSeconds: 1800, knownSeconds: 900,
      endObserved: false, rightClipped: true, hasGap: true, status: 'open', kind: 'unknown',
      sterilizationEvidence: 'unknown', heaterReported: false, endTemperatureC: null,
      energy: { ...energy, validSeconds: 900, auxiliaryElectricalKwh: null, unmeasuredAuxiliarySeconds: 300 } };
    return route.fulfill({ json: { from, to, totalCharges: 2, completeCharges: 1, truncated: false,
      thermalKwh: 4.8, electricalKwh: 1.6, performanceFactor: 3, methodVersion: 'dhw-charges-v1',
      minimumElectricalKwh: 0.2, charges: [partial, complete] } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Warmwasser-Ladetagebuch', exact: true }).click();
  const partial = page.getByRole('article', { name: 'Warmwasserladung 1', exact: true });
  const complete = page.getByRole('article', { name: 'Warmwasserladung 2', exact: true });
  await expect(partial.getByText('Am Zeitraumende offen', { exact: true })).toBeVisible();
  await expect(partial.getByText(/Heizstabstrom ist teilweise nicht gemessen/)).toBeVisible();
  await expect(partial.getByText(/Sterilisationssignal nicht vollständig aufgezeichnet/)).toBeVisible();
  await expect(complete.getByText('Ladung vollständig erfasst', { exact: true })).toBeVisible();
  await expect(complete.getByText(/· Sterilisation gemeldet/)).toBeVisible();
  await expect(complete.getByText('00:20:00', { exact: true })).toHaveCount(2);
  await expect(complete.getByRole('button', { name: 'Messwertverlauf öffnen' })).toBeVisible();
  await expect(page.getByText(/Teilbilanz: Unvollständige Ladungen/)).toBeVisible();
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 760 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('empty DHW diary does not present an all-clear claim', async ({ page }) => {
  await page.route('**/api/v1/diagnostics/dhw?*', route => route.fulfill({ json: {
    from: 0, to: 3600, totalCharges: 0, completeCharges: 0, truncated: false, charges: [],
    thermalKwh: null, electricalKwh: null, performanceFactor: null, minimumElectricalKwh: 0.2, methodVersion: 'dhw-charges-v1',
  } }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Warmwasser-Ladetagebuch', exact: true }).click();
  await expect(page.getByText(/Fehlende Daten beweisen nicht, dass keine Ladung stattgefunden hat/)).toBeVisible();
});

test('DHW diary reports load errors and supports retry', async ({ page }) => {
  await page.route('**/api/v1/diagnostics/dhw?*', route => route.fulfill({ status: 503 }));
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Warmwasser-Ladetagebuch', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText('Diagnosedaten konnten nicht geladen werden.');
  const retry = page.waitForRequest(r => r.url().includes('/api/v1/diagnostics/dhw?'));
  await page.getByRole('button', { name: 'Neu laden', exact: true }).click();
  await retry;
});
