import { test, expect } from './coverage-fixture';
import type { Page } from './coverage-fixture';

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
});

async function open(page: Page) {
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Anlagencheck', exact: true })).toHaveAttribute('aria-pressed', 'true');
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
    heater: { activeSeconds: 300, coveredSeconds: expectedSeconds - 30, unknownSeconds: 30, defrostSeconds: 120, heatingSeconds: 120, hotWaterSeconds: 60, unclassifiedActiveSeconds: 0, firstActive: (from + 600) as number | null, lastActive: (from + 1200) as number | null },
  };
}

test('plant check uses the read-only simulator API and validates bounded periods', async ({ page }) => {
  const pending = page.waitForResponse(r => r.url().includes('/api/v1/diagnostics/findings?'));
  await open(page);
  const response = await pending;
  expect(response.ok()).toBeTruthy();
  const result = await response.json();
  expect(result.methodVersion).toBe('plant-check-v2');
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
  await expect(page.getByRole('article').first().getByRole('heading', { name: 'Auffälliges Taktverhalten erkannt', exact: true })).toBeVisible();
  const runtime = page.getByRole('article', { name: 'Betriebsdaten & Systemausfälle', exact: true });
  await expect(runtime.getByText('00:10:00', { exact: true })).toHaveCount(2);
  await expect(runtime.getByText(/Unbekannte Zeiten können sich überschneiden/)).toBeVisible();
  const heater = page.getByRole('article', { name: 'Gemeldeter Heizstabeinsatz', exact: true });
  await expect(heater.getByText('00:05:00', { exact: true })).toBeVisible();
  await expect(heater).toHaveAttribute('data-tone', 'neutral');
  await expect(heater).toHaveCSS('border-left-color', 'rgb(36, 90, 199)');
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
  await expect(page.getByRole('article').getByRole('heading', { name: /nicht beurteilbar:/ })).toHaveCount(4);
  await expect(page.locator('.plant-check-findings article[data-tone="neutral"]')).toHaveCount(4);
  await expect(page.getByText('Fehlende Belege erlauben keine Entwarnung.', { exact: true })).toHaveCount(4);
  await expect(page.getByText('In dieser Prüfung unauffällig', { exact: true })).toHaveCount(0);
});

test('scoped verdicts precede concrete limitations and use green red blue in every theme', async ({ page }, info) => {
  await page.route('**/api/v1/diagnostics/findings?*', route => {
    const result = fixture(1796598000, 1796601600);
    result.findings[0].status = 'partial'; result.findings[0].coveredSeconds = 3540;
    result.cycling.shortRuns = 0;
    Object.assign(result.cycling, { hasIncompleteRuns: true });
    result.findings[3].status = 'partial'; result.heater.activeSeconds = 0;
    result.heater.firstActive = null; result.heater.lastActive = null;
    return route.fulfill({ json: result });
  });
  await open(page);
  const cycles = page.getByRole('article', { name: 'Taktverhalten', exact: true });
  const runtime = page.getByRole('article', { name: 'Betriebsdaten & Systemausfälle', exact: true });
  const energy = page.getByRole('article', { name: 'Vollständigkeit der Energiebilanz', exact: true });
  const heater = page.getByRole('article', { name: 'Gemeldeter Heizstabeinsatz', exact: true });
  await expect(cycles.getByRole('heading', { level: 4 })).toHaveText(/Keine kurzen Läufe.*\(eingeschränkt beurteilbar:.*Messabdeckung.*nicht vollständig beobachtete/);
  await expect(runtime.getByRole('heading', { level: 4 })).toHaveText(/Systemausfall von 00:10:00 erkannt \(eingeschränkt beurteilbar:.*00:02:00 abgeleitete Laufzeit/);
  await expect(energy.getByRole('heading', { level: 4 })).toHaveText(/Bilanz für erfasste Energiepaare nachvollziehbar \(eingeschränkt beurteilbar: 00:15:00 nicht bilanziert; 00:01:00 mit abgeleiteter Betriebsart; 00:00:30 Heizstabenergie unbekannt\)/);
  await expect(heater.getByRole('heading', { level: 4 })).toHaveText('Kein aktives Heizstabsignal beobachtet (eingeschränkt beurteilbar: Heizstabsignal während 00:00:30 unbekannt)');
  for (const [theme, red, green] of [['Hell','rgb(180, 35, 50)','rgb(23, 100, 53)'],['Dunkel','rgb(255, 154, 164)','rgb(140, 219, 171)'],['Nordisch','rgb(172, 51, 73)','rgb(50, 99, 71)']]) {
    await page.getByRole('button', { name: theme, exact: true }).click();
    await expect(runtime).toHaveCSS('border-left-color', red);
    await expect(energy).toHaveCSS('border-left-color', green);
    await expect(heater).toHaveAttribute('data-tone','positive');
    await expect(cycles).toHaveAttribute('data-tone','positive');
  }
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 760 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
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

test('continuous operation is positive with defrost exemptions and prominent category headings', async ({ page }, info) => {
  await page.route('**/api/v1/diagnostics/findings?*', route => {
    const result = fixture(1796598000, 1796601600);
    result.findings[0].status = 'partial'; result.findings[0].reasonCode = 'observedLongRuns';
    result.findings[0].from = result.from; result.findings[0].coveredSeconds = 3540;
    result.cycling.eligibleRuns = 0; result.cycling.shortRuns = 0;
    return route.fulfill({ json: { ...result,
      operation: { sustainedOperation: true, longestRunningSeconds: 1800, regularStops: 1, unknownSeconds: 60, minimumSeconds: 600, methodVersion: 'observed-operation-v2' },
      cycling: { ...result.cycling, hasIncompleteRuns: true, assessmentFrom: result.to - 86400, assessmentTo: result.to, evaluatedStarts: 0 },
    } });
  });
  await open(page);
  const cycles = page.getByRole('article', { name: 'Taktverhalten', exact: true });
  await expect(cycles).toHaveAttribute('data-tone', 'positive');
  await expect(cycles.getByRole('heading', { level: 4 })).toHaveText(/Keine kurzen Takte im beobachteten Betrieb \(eingeschränkt beurteilbar:.*00:01:00 ohne sichere Verdichter- oder Abtauzustände; Abtauunterbrechungen ausgenommen\)/);
  await expect(cycles.getByText(/Langer Verdichterlauf nachgewiesen: 00:30:00/)).toBeVisible();
  await expect(cycles.getByText(/Reguläre Stopps im gewählten Zeitraum: 1/)).toBeVisible();
  await expect(cycles.getByText(/Es gibt keine sicher bewertbaren abgeschlossenen/)).toHaveCount(0);
  await expect(cycles.getByText('observed-operation-v2', { exact: true })).not.toBeVisible();
  await expect(cycles.getByText(/Regel: compressor-short-runs/)).not.toBeVisible();
  await cycles.getByText('Technische Details', { exact: true }).click();
  await expect(cycles.getByText('observed-operation-v2', { exact: true })).toBeVisible();
  await expect(cycles.getByText(/Regel: compressor-short-runs/)).toBeVisible();
  await cycles.getByText('Technische Details', { exact: true }).click();
  const category = page.getByRole('article', { name: 'Betriebsdaten & Systemausfälle', exact: true }).getByRole('heading', { level: 3 });
  await expect(category).toHaveText('Betriebsdaten & Systemausfälle');
  expect(await category.evaluate(el => parseFloat(getComputedStyle(el).fontSize))).toBeGreaterThanOrEqual(20);
  expect(await category.evaluate(el => Number(getComputedStyle(el).fontWeight))).toBeGreaterThanOrEqual(700);
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 760 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('every click on Diagnose starts on Anlagencheck', async ({ page }) => {
  await open(page);
  const nav = page.getByRole('navigation', { name: 'Hauptnavigation' });
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  await nav.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Anlagencheck', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('heading', { name: 'Anlagencheck', exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Effizienzanalyse', exact: true }).click();
  await nav.getByRole('button', { name: 'Anlagenmodell', exact: true }).click();
  await nav.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Anlagencheck', exact: true })).toHaveAttribute('aria-pressed', 'true');
});
