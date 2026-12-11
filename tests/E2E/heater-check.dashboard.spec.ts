import { test, expect } from './coverage-fixture';
import type { HeaterChecksResult } from '../../web/src/HeaterChecks';

const end = 1796641200;
function fixture(): HeaterChecksResult {
  return {
    mildWeather: { from: end - 7 * 86400, to: end, status: 'normal', reasonCode: 'belowThreshold', methodVersion: 'heater-mild-weather-v1',
      mildDays: 3, assessedHeatingDays: 3, excludedDays: 2, unknownSeconds: 30, sources: ['alternative-mqtt:1'],
      provenKwh: 1.2, defrostKwh: 0.4, offSignalKwh: 2,
      days: [{ date: '2026-12-06', temperatureSeconds: 72000, meanTemperatureC: 5.2, mild: true, assessedHeatingDay: true, unknownSeconds: 14400,
        energy: { provenKwh: 1.2, defrostKwh: .4, offSignalKwh: 2, unclassifiedKwh: .1, derivedSeconds: 30 } }] },
    normalDhw: { from: end - 30 * 86400, to: end, status: 'attention', reasonCode: 'shareExceeded', methodVersion: 'heater-normal-dhw-v1', sources: ['alternative-mqtt:1'],
      eligibleCharges: 12, excludedCharges: 2, excludedSeconds: 600, sterilizationCharges: 1, incompleteSterilizationCharges: 0,
      inputKwh: 10, provenKwh: 1.4, defrostKwh: .2, offSignalKwh: .1, sharePercent: 14, derivedSeconds: 30,
      sterilizationKwh: 2, sterilizationAuxiliaryKwh: .6, sterilizationDefrostKwh: .1, exclusions: [{ reason: 'unknownSterilization', count: 2 }] },
  };
}
async function open(page: import('./coverage-fixture').Page) {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.goto('/'); await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
}

test('heater cards show scoped colored verdicts, partitions and mobile-readable evidence', async ({ page }, info) => {
  await page.route('**/api/v1/diagnostics/heaters?*', route => route.fulfill({ json: fixture() }));
  await open(page);
  const mild = page.getByRole('region', { name: 'Heizstab bei mildem Wetter', exact: true });
  const dhw = page.getByRole('region', { name: 'Heizstab bei normalen Warmwasserladungen', exact: true });
  await expect(mild).toHaveAttribute('data-tone', 'positive'); await expect(dhw).toHaveAttribute('data-tone', 'negative');
  await expect(mild.getByRole('heading', { level: 4 })).toHaveText(/Kein auffälliger.*\(eingeschränkt: 2 Tage.*00:00:30/);
  await expect(dhw.getByRole('heading', { level: 4 })).toHaveText(/Erhöhter Heizstabanteil.*\(eingeschränkt: 2 Ladungen/);
  await expect(dhw.getByText('14 %', { exact: true })).toBeVisible();
  await expect(dhw.getByText('2 · 00:10:00', { exact: true })).toBeVisible();
  await expect(dhw.getByText('Desinfektionszustand unbekannt', { exact: true })).toBeVisible();
  await expect(dhw.getByText(/heater-normal-dhw-v1/)).not.toBeVisible();
  await dhw.getByText('Technische Details', { exact: true }).click();
  await expect(dhw.getByText(/heater-normal-dhw-v1/)).toBeVisible();
  await mild.locator('summary').filter({ hasText: '2026-12-06' }).click();
  await expect(mild.getByText(/Temperaturaufzeichnung: 20:00:00/)).toBeVisible();
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 760 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  const request = page.waitForRequest(r => new URL(r.url()).searchParams.get('keys') === 'outsideTemperature');
  await mild.getByRole('button', { name: 'Messwertverlauf öffnen · Außentemperatur', exact: true }).click();
  const url = new URL((await request).url()); expect(Date.parse(url.searchParams.get('to')!)-Date.parse(url.searchParams.get('from')!)).toBe(7*86400000);
  await expect(page.getByRole('dialog')).toBeVisible();
});

test('insufficient heater evidence is neutral and the reason is visible without technical details', async ({ page }) => {
  const f = fixture(); f.mildWeather.status = 'notAssessable'; f.mildWeather.reasonCode = 'missingMeter';
  f.normalDhw.status = 'notAssessable'; f.normalDhw.reasonCode = 'tooFewCharges';
  await page.route('**/api/v1/diagnostics/heaters?*', route => route.fulfill({ json: f }));
  await open(page);
  const mild = page.getByRole('region', { name: 'Heizstab bei mildem Wetter', exact: true });
  await expect(mild).toHaveAttribute('data-tone', 'neutral');
  await expect(mild.getByRole('heading', { level: 4 })).toContainText('Ein vollständiger gemessener Zusatzstromkanal fehlt.');
  await expect(page.getByRole('region', { name: 'Heizstab bei normalen Warmwasserladungen', exact: true }).getByRole('heading', { level: 4 })).toContainText('mindestens zehn');
});

test('heater checks use independent read-only bounded API and show their fixed windows', async ({ page }) => {
  const pending = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/heaters?'));
  await open(page); const response = await pending; expect(response.ok()).toBeTruthy();
  const result = await response.json(); expect(result.methodVersion).toBe('heater-checks-v2');
  expect(result.mildWeather.days).toHaveLength(7);
  for (const card of [result.mildWeather, result.normalDhw]) {
    expect(card.signal.expectedSeconds).toBe(card.to - card.from);
    expect(card.signal.coveredSeconds + card.signal.unknownSeconds).toBe(card.signal.expectedSeconds);
  } expect(result.normalDhw.to-result.normalDhw.from).toBe(30*86400);
  const invalid = await page.request.get('/api/v1/diagnostics/heaters?to=2026-01-02T00:00:00.001Z');
  expect(invalid.status()).toBe(400); expect((await invalid.json()).errorCode).toBe('invalid_heater_check_range');
  const malformed = await page.request.get('/api/v1/diagnostics/heaters?to=2026-01-02T00:00:00'); expect(malformed.status()).toBe(400);
});

test('failed independent heater loading leaves the other checks available and can retry', async ({ page }) => {
  let first = true;
  await page.route('**/api/v1/diagnostics/heaters?*', route => {
    if (first) { first = false; return route.fulfill({ status: 500, body: '{}' }); }
    return route.fulfill({ json: fixture() });
  });
  await open(page); await expect(page.getByRole('article')).toHaveCount(4);
  const error = page.getByRole('alert').filter({ hasText: 'Heizstabprüfungen konnten nicht geladen werden.' });
  await error.getByRole('button', { name: 'Neu laden', exact: true }).click();
  await expect(page.getByRole('region', { name: 'Heizstab bei mildem Wetter', exact: true })).toBeVisible();
});

test('no heater signal in recorded portions stays positive despite source changes and gaps', async ({ page }, info) => {
  const f = fixture();
  const off = { coveredSeconds: 86400, activeSeconds: 0, unknownSeconds: 3600, expectedSeconds: 90000 };
  const json = { ...f, normalDhw: { ...f.normalDhw, status: 'notAssessable', reasonCode: 'sourceChanges',
    sources: ['alternative-mqtt:1', 'alternative-mqtt:2'], provenKwh: 0, defrostKwh: 0, sharePercent: null, signal: off } };
  await page.route('**/api/v1/diagnostics/heaters?*', route => route.fulfill({ json }));
  await open(page);
  const dhw = page.getByRole('region', { name: 'Heizstab bei normalen Warmwasserladungen', exact: true });
  await expect(dhw).toHaveAttribute('data-tone', 'positive');
  await expect(dhw.getByRole('heading', { level: 4 })).toContainText('Kein Heizstabeinsatz in belegten Abschnitten beobachtet');
  await expect(dhw.getByRole('heading', { level: 4 })).toContainText('01:00:00 ohne gültiges Heizstabsignal');
  await expect(dhw.getByText(/Gespeicherte Konfigurationsstände der Strommessung: 2/)).toBeVisible();
  await expect(dhw.getByText(/Energievergleich nicht gemeinsam bewertbar/)).toBeVisible();
  await expect(dhw.getByText('—', { exact: true }).first()).toBeVisible();
  await expect(dhw.locator('.heater-energy-assessment')).toHaveCSS('color', 'rgb(36, 90, 199)');
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 760 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('source changes in excluded charges do not invalidate the comparable energy cohort', async ({ page }) => {
  const f = fixture(); f.normalDhw.status = 'normal'; f.normalDhw.reasonCode = 'belowThreshold';
  f.normalDhw.provenKwh = .1; f.normalDhw.sharePercent = 1; f.normalDhw.excludedCharges = 1;
  f.normalDhw.exclusions = [{ reason: 'sourceChanges', count: 1 }];
  await page.route('**/api/v1/diagnostics/heaters?*', route => route.fulfill({ json: f }));
  await open(page);
  const dhw = page.getByRole('region', { name: 'Heizstab bei normalen Warmwasserladungen', exact: true });
  await expect(dhw).toHaveAttribute('data-tone', 'positive');
  await expect(dhw.getByText('Ladungen mit Quellenwechsel sind vom Energievergleich ausgeschlossen.', { exact: true })).toBeVisible();
  await expect(dhw.locator('.heater-energy-assessment')).toHaveAttribute('data-energy-status', 'normal');
});
