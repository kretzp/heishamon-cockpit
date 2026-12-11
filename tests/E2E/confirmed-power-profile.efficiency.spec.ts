import { fulfillDiagnostic } from './diagnostic-stream-fixture';
import { test, expect } from './coverage-fixture';

test('confirmed Pi and Docker sessions show one heating factor with session evidence', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.diagnostics.v1', 'on'));
  await page.route('**/api/v1/diagnostics/efficiency/stream?*', route => {
    const from = 1796920000, to = 1797006400;
    const heat = { mode: 'heat', electricalKwh: 10, thermalKwh: 52, performanceFactor: 5.2,
      validSeconds: 86400, observedSeconds: 86400, status: 'available', multipleSources: false,
      runningElectricalKwh: 10, auxiliaryElectricalKwh: 0, standbyElectricalKwh: 0,
      defrostElectricalKwh: 0, unmeasuredAuxiliarySeconds: 0 };
    const dhw = { ...heat, mode: 'dhw', performanceFactor: null, electricalKwh: null,
      thermalKwh: null, validSeconds: 0, observedSeconds: 0, status: 'noData' };
    return fulfillDiagnostic(route, { json: { from, to, expectedSeconds: 86400, validSeconds: 86400,
      minimumElectricalKwh: .5, methodVersion: 'waermewacht-energy-v4', modes: [heat, dhw],
      combined: { ...heat, mode: 'combined' }, exclusions: [], sources: [{
        electricalSource: 'alternative-mqtt', generation: 'operator-confirmed:meter', from, to, modes: [heat, dhw],
        provenance: { profile: { id: 'operator-confirmed:meter', method: 'operator-confirmed-v1', channels: 'pump:C;heater:A;W;scale=1' },
          sessions: [{ generation: '1', from, to: 1797005970 }, { generation: '2', from: 1797006120, to }] }
      }] } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Diagnose - beta', exact: true }).click();
  await page.getByRole('button', { name: 'Effizienzanalyse', exact: true }).click();
  await expect(page.getByRole('region', { name: 'Heizen', exact: true }).locator('.diagnostics-az')).toHaveText('5,2');
  const sources = page.getByRole('region', { name: 'Arbeitszahlen je Messkonfiguration', exact: true });
  await expect(sources.getByText('Messkonfiguration 1 · Bestätigte gemeinsame Messkonfiguration', { exact: true })).toBeVisible();
  await expect(sources.getByText(/Keine gemeinsame AZ:/)).toHaveCount(0);
  await sources.getByText('Energiedetails dieser Messkonfiguration', { exact: true }).click();
  await expect(sources.getByText(/2 belegte Messsitzungen/)).toBeVisible();
  await expect(sources.getByText(/Derselbe Stromzähler und dieselbe Kanalzuordnung/)).toBeVisible();
  await expect(sources.getByText(/Historischer Shelly/)).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});
