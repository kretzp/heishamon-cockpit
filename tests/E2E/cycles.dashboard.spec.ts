import { test, expect } from './coverage-fixture';

test('diagnostics is opt-in and separates starts from defrost in the simulator', async ({ page }) => {
  await page.goto('/');
  const nav = page.getByRole('navigation', { name: 'Hauptnavigation' });
  const diagnose = nav.getByRole('button', { name: 'Diagnose', exact: true });
  await expect(diagnose).toHaveCount(0);
  await nav.getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Diagnose', exact: true }).click();
  await page.getByRole('switch', { name: 'Diagnose-Reiter anzeigen' }).click();
  await expect(diagnose).toBeVisible();
  await page.reload();
  const request = page.waitForResponse(response => response.url().includes('/api/v1/diagnostics/cycles?'));
  await diagnose.click();
  expect((await request).ok()).toBeTruthy();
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
      unknownCompressorSeconds: 30, unknownDefrostSeconds: 30, timelineTruncated: false,
      timeline: [{ from: start, to: start + 30, phase: 'gap' }, { from: to - 600, to: to - 120, phase: 'defrost' }],
    } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose', exact: true }).click();
  await expect(page.getByText('Unbekannte Dauer: Verdichter 30 s, Abtausignal 30 s.')).toBeVisible();
  await expect(page.getByText('Heizen 32 min · Warmwasser 0 s · Abtauen 8 min · Sonstige 0 s')).toBeVisible();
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
