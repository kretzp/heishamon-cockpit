import { test, expect } from './coverage-fixture';
import type { Page } from './coverage-fixture';

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
});

async function open(page: Page) {
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose', exact: true }).click();
  await page.getByRole('button', { name: 'Anlagencheck', exact: true }).click();
}

function fixture(from: number, to: number) {
  const expectedSeconds = to - from;
  return { from, to, methodVersion: 'plant-check-v1',
    findings: [
      { ruleId: 'compressor-short-runs', methodVersion: '4', status: 'attention', reasonCode: 'conspicuous', from: to - 86400, to, coveredSeconds: expectedSeconds, expectedSeconds, metricKey: 'compressorFrequency' },
      { ruleId: 'recorded-runtime-coverage', methodVersion: '1', status: 'partial', reasonCode: 'missingOrDerived', from, to, coveredSeconds: expectedSeconds - 600, expectedSeconds, metricKey: 'compressorFrequency' },
      { ruleId: 'recorded-energy-coverage', methodVersion: 'waermewacht-energy-v3', status: 'partial', reasonCode: 'incompleteBalance', from, to, coveredSeconds: expectedSeconds - 900, expectedSeconds, metricKey: 'heatPowerProduction' },
      { ruleId: 'recorded-heater-use', methodVersion: '1', status: 'observed', reasonCode: 'signalActive', from, to, coveredSeconds: expectedSeconds - 30, expectedSeconds, metricKey: 'internalHeaterState' },
    ],
    cycling: { eligibleRuns: 4, shortRuns: 3, minimumRunSeconds: 600, assessmentCriticalRuns: 3, maxStartsPerHour: 4, excludedDefrostRuns: 8 },
    runtime: { systemOutageSeconds: 600, derivedRuntimeSeconds: 120, unknownOperatingSeconds: 30, unknownCompressorSeconds: 600 },
    energy: { validSeconds: expectedSeconds - 900, exclusions: [{ reason: 'invalidPower', seconds: 900 }], sources: [{ electricalSource: 'alternative-mqtt', generation: '1' }], combined: { unmeasuredAuxiliarySeconds: 30, auxiliaryElectricalKwh: null, derivedModeSeconds: 60 } },
    heater: { activeSeconds: 300, coveredSeconds: expectedSeconds - 30, unknownSeconds: 30, defrostSeconds: 120, heatingSeconds: 120, hotWaterSeconds: 60, unclassifiedActiveSeconds: 0, firstActive: from + 600, lastActive: from + 1200 },
  };
}

test('plant check uses the read-only simulator API and validates bounded periods', async ({ page }) => {
  const pending = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/findings?'));
  await open(page);
  const response = await pending;
  expect(response.ok()).toBeTruthy();
  const result = await response.json();
  expect(result.methodVersion).toBe('plant-check-v1');
  expect(result.findings).toHaveLength(4);
  await expect(page.getByRole('article')).toHaveCount(4);
  for (const query of ['from=2026-01-01T00:00:00Z&to=2026-01-09T00:00:00Z',
    'from=2026-01-01T00:00:00.001Z&to=2026-01-02T00:00:00Z']) {
    const invalid = await page.request.get('/api/v1/diagnostics/findings?' + query);
    expect(invalid.status()).toBe(400);
    expect((await invalid.json()).errorCode).toBe('invalid_plant_check_range');
  }
  const malformed = await page.request.get('/api/v1/diagnostics/findings?from=2026-01-01T00:00:00&to=2026-01-02T00:00:00Z');
  expect(malformed.status()).toBe(400);
  const next = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/findings?'));
  await page.getByRole('button', { name: 'Letzte 7 Tage', exact: true }).click();
  expect((await next).ok()).toBeTruthy();
});

test('plant check explains ranked findings, coverage and heater evidence on mobile', async ({ page }, info) => {
  await page.route('**/api/v1/diagnostics/findings?*', route => {
    const url = new URL(route.request().url());
    return route.fulfill({ json: fixture(Date.parse(url.searchParams.get('from')!) / 1000, Date.parse(url.searchParams.get('to')!) / 1000) });
  });
  await open(page);
  await expect(page.getByRole('article').first().getByRole('heading', { name: 'Kurze Verdichterläufe', exact: true })).toBeVisible();
  const runtime = page.getByRole('article', { name: 'Betriebsdaten & Systemausfälle', exact: true });
  await expect(runtime.getByText('00:10:00', { exact: true })).toHaveCount(2);
  await expect(runtime.getByText(/Unbekannte Zeiten können sich überschneiden/)).toBeVisible();
  const heater = page.getByRole('article', { name: 'Gemeldeter Heizstabeinsatz', exact: true });
  await expect(heater.getByText('00:05:00', { exact: true })).toBeVisible();
  await expect(heater.getByText(/Ein positiver Zusatzkanal allein beweist keinen eingeschalteten Heizstab/)).toBeVisible();
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 760 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  const energy = page.getByRole('article', { name: 'Vollständigkeit der Energiebilanz', exact: true });
  for (const [label, key] of [['Warmwasser', 'dhwPowerProduction'], ['Elektrische Quelle', 'alternativeHeatpumpPower']]) {
    const pending = page.waitForRequest(request => new URL(request.url()).searchParams.get('keys') === key);
    await energy.getByRole('button', { name: 'Messwertverlauf öffnen · ' + label, exact: true }).click();
    const url = new URL((await pending).url());
    expect(url.searchParams.get('from')).toBeTruthy(); expect(url.searchParams.get('to')).toBeTruthy();
    await expect(page.getByRole('dialog')).toBeVisible();
    await page.getByRole('dialog').getByRole('button', { name: 'Diagramm schließen', exact: true }).click();
  }
});

test('fully recorded cooling is explained as an intentional energy scope exclusion', async ({ page }) => {
  await page.route('**/api/v1/diagnostics/findings?*', route => {
    const result = fixture(1796598000, 1796601600);
    result.findings = [result.findings[2]];
    result.findings[0].status = 'notAssessable'; result.findings[0].coveredSeconds = 0;
    result.energy.validSeconds = 0; result.energy.exclusions = [{ reason: 'cooling', seconds: 3600 }];
    result.energy.combined.unmeasuredAuxiliarySeconds = 0; result.energy.combined.derivedModeSeconds = 0;
    return route.fulfill({ json: result });
  });
  await open(page);
  await expect(page.getByText('Kühlbetrieb', { exact: true })).toBeVisible();
  await expect(page.getByText(/Aktiver Kühlbetrieb liegt außerhalb dieser Bilanz und ist für sich keine Datenlücke/)).toBeVisible();
  await expect(page.getByText(/Prüfe bei Lücken die zugehörigen Leistungsmesswerte/)).toHaveCount(0);
});

test('missing plant-check evidence never becomes an all-clear', async ({ page }) => {
  await page.route('**/api/v1/diagnostics/findings?*', route => {
    const result = fixture(1796598000, 1796601600);
    result.findings.forEach(f => { f.status = 'notAssessable'; f.coveredSeconds = 0; });
    result.cycling.eligibleRuns = 0;
    return route.fulfill({ json: result });
  });
  await open(page);
  await expect(page.getByRole('article').getByText(/Nicht beurteilbar$/)).toHaveCount(4);
  await expect(page.getByText('Fehlende Belege erlauben keine Entwarnung.', { exact: true })).toHaveCount(4);
  await expect(page.getByText('In dieser Prüfung unauffällig', { exact: true })).toHaveCount(0);
});

test('plant check reports errors and retries without blocking the diagnosis navigation', async ({ page }) => {
  await page.route('**/api/v1/diagnostics/findings?*', route => route.fulfill({ status: 503 }));
  await open(page);
  await expect(page.getByRole('alert')).toContainText('Diagnosedaten konnten nicht geladen werden.');
  const retry = page.waitForRequest(r => r.url().includes('/api/v1/diagnostics/findings?'));
  await page.getByRole('button', { name: 'Neu laden', exact: true }).click();
  await retry;
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Takte & Abtauung', exact: true })).toBeVisible();
});
