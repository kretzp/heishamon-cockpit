import { test, expect } from './coverage-fixture';

test('diagnostics is opt-in and separates starts from defrost in the simulator', async ({ page }) => {
  await page.goto('/');
  const nav = page.getByRole('navigation', { name: 'Hauptnavigation' });
  const diagnose = nav.getByRole('button', { name: 'Diagnose - beta', exact: true });
  await expect(diagnose).toHaveCount(0);
  await nav.getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Diagnose', exact: true }).click();
  await page.getByRole('switch', { name: 'Diagnose-Reiter anzeigen' }).click();
  await expect(diagnose).toBeVisible();
  await page.reload();
  const request = page.waitForResponse(response => response.url().includes('/api/v1/diagnostics/cycles?'));
  await diagnose.click();
  await expect(page.getByRole('heading', { name: 'Diagnose - beta', exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Anlagencheck', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  expect((await request).ok()).toBeTruthy();
  const minimum = page.getByRole('combobox', { name: 'Grenze für kurze Verdichterläufe' });
  await expect(minimum).toHaveValue('10');
  const validation = await page.request.get('/api/v1/diagnostics/cycles?from=2026-01-01T00:00:00Z&to=2026-01-01T01:00:00Z&minimumRunMinutes=61');
  expect(validation.status()).toBe(400);
  const malformed = await page.request.get('/api/v1/diagnostics/cycles?from=2026-01-01T00:00:00Z&to=2026-01-01T01:00:00Z&minimumRunMinutes=abc');
  expect(malformed.status()).toBe(400);
  await expect(page.getByRole('heading', { name: 'Takte & Abtauung' })).toBeVisible();
  await expect(page.getByText('Beobachtete Verdichterstarts')).toBeVisible();
  await expect(page.getByText('Beobachtete Abtauungen')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Wärmewacht auf GitHub' })).toHaveAttribute('href', 'https://github.com/waermewacht/integration');
  await expect(page.getByRole('link', { name: 'Wärmewacht ausprobieren' })).toHaveAttribute('href', 'https://waermewacht.github.io/integration/?lang=de');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await nav.getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Diagnose', exact: true }).click();
  await page.getByRole('switch', { name: 'Diagnose-Reiter anzeigen' }).click();
  await expect(diagnose).toHaveCount(0);
});

test('defrost phase opens the matching historical chart and reports partial coverage', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/cycles?*', route => {
    const url = new URL(route.request().url());
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    const start = Date.parse(url.searchParams.get('from')!) / 1000;
    return route.fulfill({ json: {
      starts: 1, heatingStarts: 1, hotWaterStarts: 0, defrostStarts: 0, otherStarts: 0,
      runSeconds: 2400, heatingSeconds: 1920, hotWaterSeconds: 0, defrostRunSeconds: 480, otherRunSeconds: 0,
      completeRuns: 1, shortestPauseSeconds: null, defrosts: 1, defrostSeconds: 480,
      completeRunSeconds: 2400, shortestRunSeconds: 2400, longestRunSeconds: 2400,
      recentRuns: [{ from: to - 3000, to: to - 600, kind: 'mixed' }],
      shortCycling: { minimumRunSeconds: 600, eligibleRuns: 1, shortRuns: 0,
        hasIncompleteRuns: false,
        coveredSeconds: to - start - 30, expectedSeconds: to - start, status: 'partialData',
        reasonCode: 'incompleteCoverage', ruleId: 'heating-short-runs', methodVersion: '1' },
      unknownCompressorSeconds: 30, unknownDefrostSeconds: 30, timelineTruncated: false,
      timeline: [{ from: start, to: start + 30, phase: 'gap' }, { from: to - 600, to: to - 120, phase: 'defrost' }],
    } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  await expect(page.getByText('Unbekannte Dauer: Verdichter 00:00:30, Abtausignal 00:00:30.')).toBeVisible();
  await expect(page.getByText('Heizen 00:32:00 · Warmwasser 00:00:00 · Kühlen 00:00:00 · Abtauen 00:08:00 · Sonstige 00:00:00')).toBeVisible();
  await expect(page.getByText('Nur eingeschränkt beurteilbar', { exact: true })).toBeVisible();
  await expect(page.getByText('Keine kurzen Verdichterläufe beobachtet', { exact: true })).toHaveCount(0);
  await Promise.all([
    page.waitForRequest(request => {
      const url = new URL(request.url());
      return url.pathname === '/api/v1/history/intervals' && url.searchParams.get('keys') === 'defrostState';
    }),
    page.locator('.diagnostics-events li').filter({ hasText: 'Abtauen' }).getByRole('button', { name: 'Messwertverlauf öffnen' }).click(),
  ]);
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.getByRole('dialog').getByRole('heading', { name: /Abtauen.*Diagramm/ })).toBeVisible();
});

test('cooling and partially known runs retain their own operating intervals', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/cycles?*', route => {
    const url = new URL(route.request().url());
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    return route.fulfill({ json: {
      starts: 2, heatingStarts: 1, hotWaterStarts: 0, coolingStarts: 1, defrostStarts: 0, otherStarts: 0,
      runSeconds: 150, heatingSeconds: 60, hotWaterSeconds: 0, coolingSeconds: 60, defrostRunSeconds: 0, otherRunSeconds: 30,
      completeRuns: 2, shortestPauseSeconds: 30, defrosts: 0, defrostSeconds: 0,
      unknownCompressorSeconds: 0, unknownDefrostSeconds: 0, unknownOperatingSeconds: 30,
      completeRunSeconds: 150, shortestRunSeconds: 60, longestRunSeconds: 90, timelineTruncated: false,
      timeline: [{ from: to - 210, to: to - 180, phase: 'heating' }, { from: to - 180, to: to - 150, phase: 'unknown' },
        { from: to - 150, to: to - 120, phase: 'heating' }, { from: to - 90, to: to - 30, phase: 'cooling' }],
      recentRuns: [{ from: to - 210, to: to - 120, kind: 'heating', heatingSeconds: 60, unknownSeconds: 30, unknownDefrostSeconds: 0 },
        { from: to - 90, to: to - 30, kind: 'cooling', heatingSeconds: 0, coolingSeconds: 60, unknownSeconds: 0 }],
      shortCycling: { minimumRunSeconds: 600, eligibleRuns: 2, shortRuns: 2, criticalRuns: 2, assessmentCriticalRuns: 2, hasIncompleteRuns: false,
        coveredSeconds: 86370, expectedSeconds: 86400, status: 'partialData', reasonCode: 'incompleteCoverage',
        ruleId: 'heating-short-runs', methodVersion: '2' },
    } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  await expect(page.getByText('Nicht zugeordnete Betriebsabschnitte: 00:00:30.')).toBeVisible();
  await expect(page.locator('.diagnostics-events li').filter({ hasText: 'Betriebsart unbekannt' })).toHaveCount(1);
  await page.getByText('Abgeschlossene Läufe im Detail', { exact: true }).click();
  const runs = page.locator('.diagnostics-runs');
  await expect(runs.getByText('Heizlauf', { exact: true })).toBeVisible();
  await expect(runs.getByText('Kühllauf', { exact: true })).toBeVisible();
  await expect(runs.getByText('Nur 00:00:30 dieses Laufs sind nicht zugeordnet.')).toBeVisible();
  await expect(runs.getByText('Betriebsart unbekannt', { exact: true })).toHaveCount(0);
  await expect(runs.getByText('Unter Mindestlaufzeit', { exact: true })).toHaveCount(2);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('short heating finding explains evidence and threshold and links a complete run', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/cycles?*', route => {
    const url = new URL(route.request().url());
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    const start = Date.parse(url.searchParams.get('from')!) / 1000;
    const minimum = Number(url.searchParams.get('minimumRunMinutes'));
    return route.fulfill({ json: {
      starts: 2, heatingStarts: 2, hotWaterStarts: 0, defrostStarts: 0, otherStarts: 0,
      runSeconds: 1200, heatingSeconds: 1200, hotWaterSeconds: 0, defrostRunSeconds: 0, otherRunSeconds: 0,
      completeRuns: 2, shortestPauseSeconds: 30, defrosts: 0, defrostSeconds: 0,
      unknownCompressorSeconds: 0, unknownDefrostSeconds: 0, timelineTruncated: false, timeline: [],
      completeRunSeconds: 1200, shortestRunSeconds: 300, longestRunSeconds: 900,
      recentRuns: [{ from: to - 2000, to: to - 1700, kind: 'heating' }, { from: to - 1000, to: to - 100, kind: 'heating' }],
      shortCycling: { minimumRunSeconds: minimum * 60, eligibleRuns: 2,
        hasIncompleteRuns: false,
        shortRuns: minimum > 5 ? 1 : 0, coveredSeconds: to - start, expectedSeconds: to - start,
        status: minimum > 5 ? 'observedShortRuns' : 'noShortRuns', reasonCode: minimum > 5 ? 'shortRuns' : 'noShortHeatingRuns',
        ruleId: 'heating-short-runs', methodVersion: '1' },
    } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  const finding = page.getByRole('region', { name: 'Taktbewertung' });
  await expect(finding.getByText('1 von 2 bewertbaren abgeschlossenen Verdichterläufen waren kürzer als 10 Minuten.')).toBeVisible();
  await expect(finding.getByText(/Wiederkehrende kurze Läufe sind ein Anlass zur Prüfung/)).toBeVisible();
  await finding.getByText('Technische Details', { exact: true }).click();
  await expect(finding.getByText(/Voreinstellung: 10 Minuten/)).toBeVisible();
  await expect(finding.getByText('Auswertbare Betriebsdaten: 24:00:00 von 24:00:00 (100 %).')).toBeVisible();
  const changed = page.waitForResponse(response => response.url().includes('minimumRunMinutes=5'));
  await page.getByRole('combobox', { name: 'Grenze für kurze Verdichterläufe' }).selectOption('5');
  await changed;
  await expect(finding.getByText('Keine kurzen Verdichterläufe beobachtet', { exact: true })).toBeVisible();
  await expect(finding.getByText('0 von 2 bewertbaren abgeschlossenen Verdichterläufen waren kürzer als 5 Minuten.')).toBeVisible();
  await finding.getByText('Abgeschlossene Läufe im Detail', { exact: true }).click();
  await expect(finding.getByRole('listitem')).toHaveCount(2);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await finding.getByRole('button', { name: 'Messwertverlauf öffnen' }).last().click();
  await expect(page.getByRole('dialog')).toBeVisible();
});

test('missing history never displays an all-clear finding', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  await expect(page.getByText('Nicht beurteilbar', { exact: true })).toBeVisible();
  await expect(page.getByText('Keine kurzen Verdichterläufe beobachtet', { exact: true })).toHaveCount(0);
});

test('positive short-run evidence still warns about an open run with full coverage', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/cycles?*', async route => {
    const response = await route.fetch();
    const data = await response.json();
    const url = new URL(route.request().url());
    const to = Date.parse(url.searchParams.get('to')!) / 1000;
    const from = Date.parse(url.searchParams.get('from')!) / 1000;
    data.starts = 2;
    data.completeRuns = 1;
    data.completeRunSeconds = data.shortestRunSeconds = data.longestRunSeconds = 300;
    data.recentRuns = [{ from: to - 600, to: to - 300, kind: 'heating' }];
    Object.assign(data.shortCycling, { eligibleRuns: 1, shortRuns: 1,
      hasIncompleteRuns: true, coveredSeconds: to - from, expectedSeconds: to - from,
      status: 'partialData', reasonCode: 'incompleteCoverage' });
    await route.fulfill({ json: data });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Takte & Abtauung', exact: true }).click();
  const finding = page.getByRole('region', { name: 'Taktbewertung' });
  await expect(finding.getByText('Nur eingeschränkt beurteilbar', { exact: true })).toBeVisible();
  await expect(finding.getByText(/Die Datenbasis ist unvollständig/)).toBeVisible();
});
