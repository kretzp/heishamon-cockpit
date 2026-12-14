import { openOverview } from './coverage-fixture';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test, expect, chromium } from './coverage-fixture';

test('overview visibility keeps new tiles opt-in and persists both sections', async ({ page }) => {
  await page.addInitScript(() => {
    const key = 'heishamon-cockpit.overview-order.v1';
    if (!localStorage.getItem(key)) localStorage.setItem(key, JSON.stringify({ temperatures: ['dhwTemperature', 'flowTemperature'] }));
  });
  await page.goto('/');
  await openOverview(page);
  const newTiles = [
    ['outsidePipeTemperature', 'Rohrtemperatur Außengerät'],
    ['evaporatorOutletTemperature', 'Verdampferaustritts-temperatur'],
    ['dischargeTemperature', 'Verdichteraustritts-temperatur'],
  ];
  await page.getByRole('button', { name: 'Kacheln anordnen', exact: true }).click();
  for (const [key, label] of newTiles) {
    await expect(page.locator(`[data-sort-key="${key}"]`)).toHaveCount(0);
    const checkbox = page.getByRole('checkbox', { name: label, exact: true });
    await expect(checkbox).not.toBeChecked();
    await checkbox.check();
  }
  await page.getByRole('checkbox', { name: 'Durchfluss', exact: true }).uncheck();
  const statusVisibility = page.getByRole('group', { name: 'Sichtbare Betriebszustände', exact: true });
  await expect(statusVisibility.getByRole('checkbox')).toHaveCount(7);
  await expect(statusVisibility.getByRole('checkbox', { name: 'Heizungsregelung', exact: true })).toBeChecked();
  await statusVisibility.getByRole('checkbox', { name: 'Flüstermodus', exact: true }).uncheck();
  await page.reload();
  await openOverview(page);
  await expect(page.locator('[data-sort-group="temperatures"] article').first()).toHaveAttribute('data-sort-key', 'dhwTemperature');
  for (const [key] of newTiles) {
    await expect(page.locator(`[data-sort-key="${key}"] .value`)).toHaveText(/-?\d+,\d{2} °C/);
    await expect(page.locator(`[data-sort-key="${key}"] svg[data-metric-icon]`)).toHaveCount(1);
  }
  await expect(page.locator('[data-sort-key="mainTargetTemperature"]')).toHaveCount(0);
  await expect(page.getByRole('checkbox', { name: 'Vorlauf-Soll (Anlage)', exact: true })).toHaveCount(0);
  await expect(page.locator('[data-sort-key="waterFlow"]')).toHaveCount(0);
  await expect(page.locator('[data-sort-group="details"] [data-sort-key="quietMode"]')).toHaveCount(0);
  await page.getByRole('button', { name: 'Rohrtemperatur Außengerät – Diagramm öffnen' }).click();
  await expect(page.getByRole('dialog')).toContainText('Rohrtemperatur Außengerät');
});

test('desktop model balances readable animation and wider status', async ({ page }, info) => {
  test.skip(info.project.name !== 'desktop', 'Desktop-specific layout');
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto('/');
  await expect(page.locator('.plant-model')).toHaveClass(/water-active/);
  const buttons = await page.locator('.plant-canvas .plant-components').boundingBox();
  const status = await page.locator('.plant-inspector').boundingBox();
  const animation = await page.locator('.plant-diagram').boundingBox();
  expect(animation!.height).toBeGreaterThanOrEqual(370);
  expect(animation!.height).toBeLessThanOrEqual(480);
  expect(buttons!.y).toBeGreaterThanOrEqual(animation!.y + animation!.height);
  expect(status!.width).toBeGreaterThanOrEqual(320);
  await page.screenshot({ path: info.outputPath('compact-desktop.png') });
});

test('plant rotors rotate around fixed local axes and inspector follows desktop layout', async ({ page }, info) => {
  await page.goto('/');
  const model = page.locator('.plant-model');
  await expect(model).toHaveClass(/water-active/);
  await expect(model.locator('.rotor-anchor')).toHaveCount(2);
  const samples = await model.locator('.rotor-anchor').evaluateAll(anchors => anchors.map(anchor => {
    const rotor = anchor.querySelector('.fan,.pump') as SVGGraphicsElement;
    const fixed = anchor as SVGGraphicsElement;
    const animation = rotor.getAnimations()[0];
    const duration = Number(animation.effect!.getComputedTiming().duration);
    animation.pause();
    const center = new DOMPoint(0, 0).matrixTransform(fixed.getCTM()!);
    const errors = [.05, .25, .5, .75, .95].map(phase => {
      animation.currentTime = duration * phase;
      const actual = new DOMPoint(0, 0).matrixTransform(rotor.getCTM()!);
      return Math.hypot(center.x - actual.x, center.y - actual.y);
    });
    animation.play();
    return { rotor: rotor.getAttribute('class'), errors };
  }));
  for (const sample of samples) for (const error of sample.errors) expect(error, sample.rotor!).toBeLessThan(.01);
  const drawing = await page.locator('.plant-canvas').boundingBox();
  const inspector = await page.locator('.plant-inspector').boundingBox();
  if (info.project.name === 'desktop') {
    expect(inspector!.x).toBeGreaterThanOrEqual(drawing!.x + drawing!.width);
    expect(Math.abs(inspector!.y - drawing!.y)).toBeLessThan(2);
  } else expect(inspector!.y).toBeGreaterThanOrEqual(drawing!.y + drawing!.height);
  await page.locator('.plant-canvas').getByRole('button', { name: 'Hydraulik', exact: true }).click();
  await expect(page.locator('.plant-inspector h2')).toHaveText('Anlagenstatus');
  await expect(page.locator('.plant-component-readings h3')).toHaveText('Hydraulik');
  if (info.project.name === 'desktop') {
    const buttons = await page.locator('.plant-canvas .plant-components').boundingBox();
    const animation = await page.locator('.plant-diagram-scroll').boundingBox();
    expect(buttons!.y).toBeGreaterThanOrEqual(animation!.y + animation!.height);
    const readings = await page.locator('.plant-component-readings').boundingBox();
    expect(readings!.x).toBeGreaterThanOrEqual(buttons!.x + buttons!.width);
  }
  await expect(page.locator('.plant-inspector')).toContainText('18,6 l/min');
  await expect(page.locator('.plant-inspector')).toContainText('1,60 bar');
  await expect(page.locator('.plant-inspector')).toContainText('4,50 K');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.screenshot({ path: info.outputPath('plant-model-inspector.png'), fullPage: true });
});

test('Anlagenmodell is the first and initial view with actual telemetry and automatic housing', async ({ page }, info) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto('/');
  const navigation = page.getByRole('navigation');
  await expect(navigation.getByRole('button').first()).toHaveText('Anlagenmodell');
  await expect(navigation.getByRole('button', { name: 'Anlagenmodell', exact: true })).toHaveAttribute('aria-current', 'page');
  await expect(page.getByRole('main', { name: 'Anlagenmodell' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Anlagenmodell', exact: true })).toBeVisible();
  await expect(page.locator('.plant-model #flow-value')).toHaveText('34,50 °C');
  await expect(page.locator('.plant-model #return-value')).toHaveText('30,00 °C');
  await expect(page.locator('.plant-model [data-family="l"]')).toBeVisible();
  await expect(page.locator('.plant-model [data-pump-location="indoor"]')).toBeVisible();
  await page.locator('.plant-model .pump').evaluate(el => el.setAttribute('data-continuity', 'same-node'));
  await expect(page.locator('.plant-model')).toHaveClass(/water-active/);
  await expect(page.getByRole('button', { name: 'Modell konfigurieren', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Animation pausieren', exact: true }).click();
  await expect(page.locator('.plant-model .pump')).toHaveCSS('animation-play-state', 'paused');
  await expect(page.locator('.plant-model .pump')).toHaveAttribute('data-continuity', 'same-node');
  await page.getByRole('button', { name: 'Animation fortsetzen', exact: true }).click();
  await expect(page.locator('.plant-model .pump')).toHaveCSS('animation-play-state', 'running');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.screenshot({ path: info.outputPath('plant-model.png'), fullPage: true });
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Anlagenmodell', exact: true })).toBeVisible();
  expect(errors).toEqual([]);
});

test('installation model configuration is editable only for administrators and survives reload', async ({ page }) => {
  let role = 'admin';
  let writes = 0;
  let stored = { zones: 1, zone1: 'floor', zone2: 'radiator', tank: true, buffer: false, sensors: true, motion: true, speed: 1 };
  let revision = 0;
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: { loginRequired: false, authenticated: true, role, csrfToken: 'test-csrf' } }));
  await page.route('**/api/v1/settings/plant-model', async route => {
    if (route.request().method() === 'POST') {
      const input = route.request().postDataJSON();
      expect(role).toBe('admin'); expect(input.revision).toBe(revision);
      expect(route.request().headers()['x-csrf-token']).toBe('test-csrf');
      stored = input.configuration; revision++; writes++;
    }
    await route.fulfill({ json: { configuration: stored, revision, editable: true } });
  });
  await page.goto('/');
  await page.getByRole('button', { name: 'Modell konfigurieren', exact: true }).click();
  const config = page.getByRole('region', { name: 'Modell konfigurieren', exact: true });
  await config.getByLabel('Heizkreise', { exact: true }).selectOption('2');
  await config.getByLabel('Heizkreis 1', { exact: true }).selectOption('radiator');
  await config.getByLabel('Reihenpuffer anzeigen', { exact: true }).check();
  await config.getByRole('button', { name: 'Speichern', exact: true }).click();
  await expect(config).toHaveCount(0);
  expect(writes).toBe(1);
  await page.reload();
  await expect(page.locator('#plant-zone2')).toBeVisible();
  await expect(page.locator('#plant-buffer')).toBeVisible();
  await expect(page.locator('#zone1-label')).toContainText('Heizkörper');
  role = 'reader';
  await page.reload();
  await expect(page.locator('#plant-zone2')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Modell konfigurieren', exact: true })).toHaveCount(0);
  expect(writes).toBe(1);
});

test('Anlagenmodell displays stale temperatures without animation or unknown model assumptions', async ({ page, request }) => {
  const snapshot = await (await request.get('/api/v1/snapshot')).json();
  await page.route('**/api/v1/snapshot', route => route.fulfill({ json: {
    ...snapshot, revision: Number.MAX_SAFE_INTEGER,
    heatPumpModel: { known: false, rawIdentifier: 'UNRECOGNIZED', displayName: 'UNRECOGNIZED' },
    values: snapshot.values.map((v: { key: string }) => ({ ...v, quality: 'stale' }))
  } }));
  await page.goto('/');
  await expect(page.locator('.plant-model #flow-value')).toHaveText('34,50 °C');
  await expect(page.locator('.plant-model [data-family="generic"]')).toBeVisible();
  await expect(page.locator('.plant-model')).not.toHaveClass(/water-active|fan-active|refrigerant-active/);
  await expect(page.locator('.plant-model [data-pump-location]')).toHaveCount(0);
});

async function mockAdminSettings(page: import('./coverage-fixture').Page) {
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: {
    loginRequired: true, authenticated: true, username: 'review-admin', role: 'admin', csrfToken: 'test-csrf'
  } }));
  // Capture before interception: late browser requests must not depend on an
  // API response whose request context may already be disposed during teardown.
  const response = await page.request.get('/api/v1/system', { failOnStatusCode: true });
  const system = await response.json().finally(() => response.dispose());
  await page.route('**/api/v1/system', route => route.fulfill({ json: { ...system, settingsEnabled: true } }));
  await page.route('**/api/v1/settings', route => route.fulfill({ json: {
    values: { plantName: 'Test plant', retentionDays: 700, revision: 0 }, enabled: true,
    source: 'simulator', sampleSeconds: 5, activeRetentionDays: 700, restartRequired: false
  } }));
  await page.route('**/api/v1/users', route => route.fulfill({ json: [] }));
  await page.route('**/api/v1/settings/control', route => route.fulfill({ json: {
    enabled: false, active: false, revision: 0, source: 'simulator', brokerMatches: true
  } }));
  await page.route('**/api/v1/settings/mqtt', route => route.fulfill({ json: {
    host: '127.0.0.1', port: 18883, prefix: 'cockpit_test', useTls: null,
    credentialsConfigured: false, revision: 0
  } }));
}

test('settings system mock survives disposal of its setup request context', async ({ page }) => {
  await mockAdminSettings(page);
  await page.request.dispose();
  const systemResponse = page.waitForResponse(response => response.url().endsWith('/api/v1/system'));
  await page.goto('/');
  expect((await (await systemResponse).json()).settingsEnabled).toBe(true);
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await expect(page.getByLabel('Anlagenname', { exact: true })).toHaveValue('Test plant');
});

test('MQTT settings require a credential decision when changing brokers', async ({ page }) => {
  await mockAdminSettings(page);
  await page.route('**/api/v1/settings/mqtt', route => route.fulfill({ json: {
    host: 'broker.invalid', port: 8883, prefix: 'cockpit_test', useTls: true,
    credentialsConfigured: true, revision: 1
  } }));
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await expect(page.locator('#content')).toBeFocused();
  await page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true }).click();
  const form = page.locator('form').filter({ has: page.locator('input[value="cockpit_test"]') });
  await form.getByLabel('Broker-Adresse', { exact: true }).fill('changed.invalid');
  await expect(form.getByRole('alert')).toContainText('Zugangsdaten');
  await expect(form.locator('button[type="submit"]')).toBeDisabled();
  await form.locator('select').selectOption('clear');
  await expect(form.locator('button[type="submit"]')).toBeEnabled();
});

test('MQTT settings save an explicit false for initially unspecified TLS', async ({ page }) => {
  await mockAdminSettings(page);
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true }).click();
  // Select by form to keep the request assertion independent of translated text.
  const form = page.locator('form').filter({ has: page.locator('input[value="cockpit_test"]') });
  await expect(form).toBeVisible();
  const hostBox = await form.getByLabel('Broker-Adresse', { exact: true }).boundingBox();
  const portBox = await form.getByLabel('Broker-Port', { exact: true }).boundingBox();
  expect(hostBox).not.toBeNull(); expect(portBox).not.toBeNull();
  if (page.viewportSize()!.width > 650) expect(Math.abs(hostBox!.y - portBox!.y)).toBeLessThanOrEqual(1);
  else expect(portBox!.y).toBeGreaterThan(hostBox!.y);
  expect(Math.abs(hostBox!.height - portBox!.height)).toBeLessThanOrEqual(1);
  await form.locator('input').first().fill('broker.example');
  await expect(form.locator('input[type="checkbox"]')).not.toBeChecked();
  const request = page.waitForRequest(request => request.url().endsWith('/api/v1/settings/mqtt') && request.method() === 'POST');
  await form.locator('button[type="submit"], button:not([type])').click();
  expect((await request).postDataJSON()).toMatchObject({ host: 'broker.example', useTls: false });
});

for (const endpoint of ['control', 'mqtt']) test(`MQTT initial ${endpoint} load failure can be retried`, async ({ page }) => {
  await mockAdminSettings(page);
  let failing = true;
  await page.route(`**/api/v1/settings/${endpoint}`, route => failing
    ? route.fulfill({ status: 503, json: {} }) : route.fallback());
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true }).click();
  const panel = page.getByRole('tabpanel');
  await expect(panel.getByLabel('Broker-Adresse', { exact: true })).toHaveCount(0);
  const retry = panel.getByRole('button', { name: 'Broker-Einstellungen neu laden', exact: true });
  await expect(retry).toBeVisible();
  failing = false;
  await retry.click();
  await expect(panel.getByLabel('Broker-Adresse', { exact: true })).toBeEnabled();
});

test('MQTT editing is blocked during control and unlocks after control settings change', async ({ page }) => {
  await mockAdminSettings(page);
  let enabled = true;
  await page.route('**/api/v1/settings/control', route => route.fulfill({ json: {
    enabled, active: enabled, externalMode: false, source: 'mqtt', revision: 1, brokerMatches: true
  } }));
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true }).click();
  const panel = page.locator('section.panel').filter({ has: page.getByRole('heading', { name: 'MQTT-Broker', exact: true }) });
  await expect(panel.getByLabel('Broker-Adresse', { exact: true })).toBeDisabled();
  await expect(panel.getByRole('button', { name: 'Broker-Einstellungen speichern', exact: true })).toBeDisabled();
  await expect(panel.getByRole('status')).toContainText('Nur lesen');
  enabled = false;
  await page.evaluate(() => window.dispatchEvent(new Event('cockpit-control-changed')));
  await expect(panel.getByLabel('Broker-Adresse', { exact: true })).toBeEnabled();
  await expect(panel.getByRole('button', { name: 'Broker-Einstellungen speichern', exact: true })).toBeEnabled();
});

test('MQTT editing explains startup configuration locks', async ({ page }) => {
  await mockAdminSettings(page);
  await page.route('**/api/v1/settings/control', route => route.fulfill({ json: {
    enabled: false, active: true, externalMode: true, source: 'mqtt', revision: 1, brokerMatches: true
  } }));
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true }).click();
  const panel = page.locator('section.panel').filter({ has: page.getByRole('heading', { name: 'MQTT-Broker', exact: true }) });
  await expect(panel.getByLabel('Broker-Adresse', { exact: true })).toBeDisabled();
  await expect(panel.getByRole('status')).toContainText('Startkonfiguration');
});

test('session lookup outage preserves drafts and blocks interaction until recovery', async ({ page }) => {
  await mockAdminSettings(page);
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  const name = page.getByLabel('Anlagenname', { exact: true });
  await name.fill('Unsaved plant name');
  await page.route('**/api/v1/auth/session', route => route.abort('failed'));
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await expect(name).toHaveValue('Unsaved plant name');
  await expect(name.locator('xpath=ancestor::*[@inert]')).toHaveCount(1);
  let saves = 0;
  await page.route('**/api/v1/settings', route => {
    if (route.request().method() !== 'POST') return route.fallback();
    saves++;
    return route.fulfill({ json: {} });
  });
  // Even a scripted submit must not bypass the write guard while access is unknown.
  await name.evaluate(input => input.closest('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
  await expect(page.locator('.settings-content').getByRole('alert').filter({ hasText: 'Anmeldedienst' })).toBeVisible();
  expect(saves).toBe(0);
  await page.unroute('**/api/v1/auth/session');
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: {
    loginRequired: true, authenticated: true, username: 'review-admin', role: 'admin', csrfToken: 'test-csrf'
  } }));
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await expect(page.locator('[inert]')).toHaveCount(0);
  await expect(name).toHaveValue('Unsaved plant name');
  // An authoritative expired session must still remove the protected UI.
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: {
    loginRequired: true, authenticated: false, csrfToken: 'test-csrf'
  } }));
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await expect(page.getByRole('heading', { name: 'Anmelden', exact: true })).toBeVisible();
  await expect(name).toHaveCount(0);
});

test('an older session response cannot restore access after a newer unauthorized response', async ({ page }) => {
  await mockAdminSettings(page);
  await page.goto('/');
  await expect(page.getByRole('navigation')).toBeVisible();
  // Finish startup auth reads before intercepting AccessGate's focus checks.
  // Leaving the model also cancels its component-owned session request; holding
  // that request would test an unmount abort instead of a stale access result.
  await openOverview(page);
  await expect(page.locator('.plant-model')).toHaveCount(0);
  await expect(page.locator('.header-connection')).toContainText('HeishaMon online');
  let requests = 0;
  let releaseOlder!: () => void;
  let olderArrived!: () => void;
  const olderPending = new Promise<void>(resolve => { olderArrived = resolve; });
  const release = new Promise<void>(resolve => { releaseOlder = resolve; });
  await page.route('**/api/v1/auth/session', async route => {
    if (++requests === 1) {
      olderArrived();
      await release;
      await route.fulfill({ json: { loginRequired: true, authenticated: true, username: 'review-admin', role: 'admin' } });
    } else await route.fulfill({ status: 401 });
  });
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await olderPending;
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await expect(page.getByRole('heading', { name: 'Anmelden', exact: true })).toBeVisible();
  const completed = page.waitForResponse(response => response.url().endsWith('/auth/session') && response.status() === 200);
  releaseOlder();
  await completed;
  // Flush the response and React update, rather than relying on an arbitrary sleep.
  await page.evaluate(() => new Promise<void>(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve()))));
  await expect(page.getByRole('navigation')).toHaveCount(0);
});

test('a resource 401 removes protected content even when the session service is unavailable', async ({ page }) => {
  await mockAdminSettings(page);
  await page.goto('/');
  await expect(page.getByRole('navigation')).toBeVisible();
  await page.route('**/api/v1/auth/session', route => route.abort('failed'));
  await page.route('**/api/v1/settings', route => route.fulfill({ status: 401 }));
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Anmelden', exact: true })).toBeVisible();
  await expect(page.getByRole('navigation')).toHaveCount(0);
});

test('optional simulator login retains public drafts when credentials expire', async ({ page }) => {
  await mockAdminSettings(page);
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: {
    loginRequired: false, authenticated: true, role: 'admin', csrfToken: 'test-csrf'
  } }));
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  const name = page.getByLabel('Anlagenname', { exact: true });
  await name.fill('Public simulator draft');
  await page.route('**/api/v1/auth/session', route => route.abort('failed'));
  await page.route('**/api/v1/settings', route => route.fulfill({ status: 401 }));
  await page.getByRole('button', { name: 'Neu laden / Verwerfen', exact: true }).click();
  await expect(name.locator('xpath=ancestor::*[@inert]')).toHaveCount(1);
  await expect(name).toHaveValue('Public simulator draft');
  await expect(page.locator('.access-page')).toHaveCount(0);
});

test('successful logout removes protected content even if its session refresh fails', async ({ page }) => {
  await mockAdminSettings(page);
  let loggedOut = false;
  await page.route('**/api/v1/auth/session', route => loggedOut ? route.abort('failed') : route.fulfill({ json: {
    loginRequired: true, authenticated: true, username: 'review-admin', role: 'admin', csrfToken: 'test-csrf'
  } }));
  await page.route('**/api/v1/auth/logout', route => {
    loggedOut = true;
    return route.fulfill({ status: 204 });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Abmelden', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Anmelden', exact: true })).toBeVisible();
  await expect(page.getByRole('navigation')).toHaveCount(0);
});

test('account action ends navigation and preserves login logout and error handling', async ({ page }, info) => {
  let authenticated = true, rejectLogout = true;
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: {
    loginRequired: true, authenticated, username: authenticated ? 'simulation' : undefined, role: 'operator', csrfToken: 'simulated-csrf'
  } }));
  await page.route('**/api/v1/auth/logout', route => {
    expect(route.request().headers()['x-csrf-token']).toBe('simulated-csrf');
    if (rejectLogout) return route.fulfill({ status: 503 });
    authenticated = false;
    return route.fulfill({ json: {} });
  });
  await page.route('**/api/v1/auth/login', route => {
    expect(route.request().method()).toBe('POST');
    expect(route.request().headers()['x-csrf-token']).toBe('simulated-csrf');
    authenticated = true;
    return route.fulfill({ json: {} });
  });
  await page.goto('/');
  const nav = page.getByRole('navigation', { name: 'Hauptnavigation' });
  const logout = nav.getByRole('button', { name: 'Abmelden', exact: true });
  await expect(nav.getByRole('button').last()).toHaveAccessibleName('Abmelden');
  await expect(logout).toContainText('simulation');
  await expect(page.locator('.access-bar')).toHaveCount(0);
  await page.evaluate(() => window.scrollTo(0, 1000));
  await logout.focus(); await page.keyboard.press('Enter');
  await expect(nav.getByRole('alert')).toBeVisible();
  await expect(logout).toBeEnabled();
  rejectLogout = false;
  await logout.click();
  await expect(page.getByRole('heading', { name: 'Anmelden', exact: true })).toBeVisible();
  await expect(page.getByRole('navigation')).toHaveCount(0);
  await page.getByLabel('Benutzername', { exact: true }).fill('simulation');
  await page.getByLabel('Passwort', { exact: true }).fill('simulated-test-only');
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click();
  await expect(nav.getByRole('button').last()).toHaveAccessibleName('Abmelden');
  if (info.project.name === 'mobile') await page.setViewportSize({ width: 320, height: 740 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.screenshot({ path: info.outputPath('account-menu.png') });
});

test('navigation stays reachable while scrolling', async ({ page }, info) => {
  await page.goto('/');
  await expect(page.locator('.navigation')).toBeVisible();
  await page.evaluate(() => window.scrollTo(0, 1200));
  await expect.poll(() => page.evaluate(() => scrollY)).toBeGreaterThan(100);
  const box = await page.locator('.navigation').boundingBox();
  expect(box!.y).toBeCloseTo(0, 0);
  expect(box!.height).toBeLessThanOrEqual(page.viewportSize()!.height);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.screenshot({ path: info.outputPath('sticky-navigation.png') });
  const history = page.getByRole('navigation').getByRole('button', { name: 'Verlauf', exact: true });
  await history.click();
  await expect(history).toBeVisible();
});

test('simulated dashboard, readonly API and honest placeholders', async ({ page, request }, testInfo) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto('/'); await openOverview(page);
  await expect(page.getByText('SIMULATION · Alle Messwerte und Verbindungszustände sind simuliert.')).toBeVisible();
  await expect(page.getByRole('article', { name: 'Vorlauf', exact: true })).toContainText('34,50');
  await expect(page.getByRole('article', { name: 'Spreizung', exact: true })).toContainText('4,5');
  await expect(page.getByRole('article', { name: 'Innen', exact: true })).toContainText('21,5');
  await expect(page.locator('.temperature-grid h2')).toHaveText(['Vorlauf / Soll', 'Rücklauf', 'Spreizung / Soll', 'Außen', 'Innen / Soll', 'Warmwasser / Soll']);
  await expect(page.getByRole('article', { name: 'Fehlerstatus', exact: true }).getByText('Fehlerstatus unbekannt', { exact: true })).toBeVisible();
  await expect(page.getByRole('alert')).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.screenshot({ path: testInfo.outputPath('dashboard.png'), fullPage: true });
  if (testInfo.project.name === 'desktop') {
    await page.setViewportSize({ width: 1920, height: 1080 });
    const outside = await page.getByRole('article', { name: 'Außentemperatur', exact: true }).boundingBox();
    const inside = await page.getByRole('article', { name: 'Innen', exact: true }).boundingBox();
    expect(inside!.y).toBe(outside!.y);
    expect(inside!.x).toBeGreaterThan(outside!.x + outside!.width);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
    await page.screenshot({ path: testInfo.outputPath('dashboard-wide.png'), fullPage: true });
    await page.setViewportSize({ width: 1280, height: 720 });
  }
  for (const name of ['Verlauf', 'Steuerung', 'Ereignisse', 'Einstellungen']) {
    await page.getByRole('button', { name }).click();
    if (name === 'Steuerung') {
      await expect(page.getByRole('heading', { name: 'Noch nicht verfügbar' })).toBeVisible();
      // Layout editing is available even when plant commands are disabled.
      await expect(page.getByRole('button', { name: 'Kacheln anordnen', exact: true })).toBeEnabled();
      for (const control of await page.locator('main button, main input, main select').filter({ hasNotText: 'Kacheln anordnen' }).all()) await expect(control).toBeDisabled();
    } else if (name === 'Einstellungen') {
      await expect(page.getByLabel('Anlagenname', {exact:true})).toBeDisabled();
      await expect(page.getByRole('button', {name:'Verlauf / CSV-Export öffnen'})).toBeEnabled();
    } else if (name === 'Verlauf') {
      await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: 'CSV exportieren' })).toBeEnabled();
      await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: '700 Tage', exact: true })).toBeVisible();
    } else {
      await expect(page.getByLabel('Ereignisart', { exact: true })).toBeEnabled();
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
    await page.screenshot({ path: testInfo.outputPath(`${name}.png`), fullPage: true });
  }
  const sys = await (await request.get('/api/v1/system')).json();
  expect(sys).toMatchObject({ source: 'simulator', readOnly: true, capabilities: ['snapshot', 'liveTelemetry', 'history', 'events', 'csv'] });
  expect(JSON.stringify(sys)).not.toMatch(/password|username|host|prefix/i);
  const one = await (await request.get('/api/v1/snapshot')).json();
  const two = await (await request.get('/api/v1/snapshot')).json();
  expect(two.revision).toBeGreaterThan(one.revision);
  expect(two.instanceId).toBe(sys.instanceId);
  expect(two.values.find((v: { key: string }) => v.key === 'activeError').value).toBeNull();
  expect((await request.post('/api/v1/commands', { data: {} })).status()).toBe(404);
  expect((await request.post('/api/v1/snapshot', { data: {} })).status()).toBe(405);
  expect((await request.get('/health/live')).ok()).toBeTruthy();
  expect(errors).toEqual([]);
});

test('keyboard navigation has visible focus', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('button', { name: 'Übersicht', exact: true })).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Zum Inhalt' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(page.getByTestId('language-picker')).toBeFocused();
  for (const name of ['Hell', 'Dunkel', 'Nordisch']) {
    await page.keyboard.press('Tab');
    await expect(page.getByRole('button', { name, exact: true })).toBeFocused();
  }
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Anlagenmodell', exact: true })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Übersicht', exact: true })).toBeFocused();
  const focusStyle = await page.getByRole('button', { name: 'Übersicht' }).evaluate(el => getComputedStyle(el).outlineStyle);
  expect(focusStyle).not.toBe('none');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Enter');
  await expect(page.getByRole('heading', { name: 'Verlauf', exact: true })).toBeVisible();
});

test('transport loss makes values stale and reconnect fetches full snapshot', async ({ page, context }) => {
  let snapshotRequests = 0;
  page.on('request', r => { if (r.url().endsWith('/api/v1/snapshot')) snapshotRequests++; });
  await page.goto('/'); await openOverview(page);
  const flow = page.getByRole('article', { name: 'Vorlauf', exact: true });
  await expect(flow).toContainText('Aktuell');
  await expect.poll(() => snapshotRequests).toBeGreaterThan(0);
  const before = snapshotRequests;
  await context.setOffline(true);
  await expect(page.getByRole('alert').filter({ hasText: 'Liveverbindung zum Backend' })).toBeVisible({ timeout: 15000 });
  await expect(flow).toContainText('Veraltet');
  await context.setOffline(false);
  await expect.poll(() => snapshotRequests, { timeout: 30000 }).toBeGreaterThan(before);
  await expect(flow).toContainText('Aktuell');
  await expect(page.getByRole('alert')).toHaveCount(0);
});


test('M2 history, CSV and events use bounded read-only APIs', async ({ page, request }) => {
  await expect.poll(async () => (await (await request.get('/api/v1/storage')).json()).state).toBe('ready');
  const storage = await (await request.get('/api/v1/storage')).json();
  expect(storage.retentionDays).toBe(700);
  const to = new Date(Date.now() + 1000).toISOString();
  const from = new Date(Date.now() - 3600000).toISOString();
  const params = new URLSearchParams({ keys: 'flowTemperature,indoorTemperature', from, to, bucketSeconds: '30' });
  const history = await request.get('/api/v1/history?' + params);
  expect(history.ok()).toBeTruthy();
  const data = await history.json();
  expect(data.series).toHaveLength(2);
  expect(data.series[1].key).toBe('indoorTemperature');
  expect(data.series[0].source).toBe('simulator');
  expect(data.series[0].points.some((p: { samples: number }) => p.samples > 0)).toBeTruthy();
  const csv = await request.get('/api/v1/export.csv?' + params);
  expect(csv.ok()).toBeTruthy();
  expect(csv.headers()['content-type']).toContain('text/csv');
  expect(await csv.text()).toContain('timeUtc;key;value;unit;quality;source;receivedAtUtc;retained');
  expect(await csv.text()).toContain('simulator');
  const invalid = await request.get('/api/v1/history?keys=bad&from=' + from + '&to=' + to);
  expect(invalid.status()).toBe(400);
  expect(await invalid.json()).toMatchObject({ errorCode: 'invalid_keys' });
  const tooLong = new URLSearchParams({ keys: 'flowTemperature', from: new Date(Date.now() - 701 * 86400000).toISOString(), to, bucketSeconds: '86400' });
  expect((await request.get('/api/v1/history?' + tooLong)).status()).toBe(400);
  const fullRange = new URLSearchParams({ keys: 'flowTemperature', from: new Date(Date.parse(to) - 700 * 86400000).toISOString(), to, bucketSeconds: '86400' });
  expect((await request.get('/api/v1/history?' + fullRange)).ok()).toBeTruthy();
  expect((await request.get('/api/v1/export.csv?' + fullRange)).status()).toBe(400);
  const events = await (await request.get('/api/v1/events?kind=system')).json();
  expect(events.items.length).toBeGreaterThan(0);
  expect(events.items.every((e: { kind: string }) => e.kind === 'system')).toBeTruthy();
  expect((await request.delete('/api/v1/events')).status()).toBe(405);
  await page.goto('/'); await openOverview(page);
  await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: 'CSV exportieren' })).toBeEnabled();
  const download = page.waitForEvent('download');
  await page.locator('[data-history-kind="temperature"]').getByRole('button', { name: 'CSV exportieren' }).click();
  expect((await download).suggestedFilename()).toMatch(/^Temperaturverlauf-\d{8}-\d{6}\.csv$/);
  await page.locator('[data-history-kind="temperature"]').getByRole('button', { name: '700 Tage', exact: true }).click();
  await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: '700 Tage', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('button', { name: 'Ereignisse', exact: true }).click();
  await page.getByLabel('Ereignisart', { exact: true }).selectOption('system');
  await expect(page.locator('.event-list')).toContainText('Aufzeichnung gestartet');
});


test('storage failure remains visible while live readings continue', async ({ page }) => {
  await page.route('**/api/v1/storage', route => route.fulfill({ json: { state: 'failed', lastWriteUtc: null, sampleSeconds: 30, retentionDays: 700 } }));
  await page.goto('/'); await openOverview(page);
  await expect(page.getByRole('alert').filter({ hasText: 'Aufzeichnung gestört' })).toBeVisible();
  await expect(page.getByRole('article', { name: 'Vorlauf', exact: true })).toContainText('Aktuell');
});


test('temperature chart does not connect a missing interval', async ({ page }) => {
  await page.route('**/api/v1/history?*', route => { const q = new URL(route.request().url()).searchParams; const from = q.get('from')!;
    return route.fulfill({ json: { from, to: q.get('to'), bucketSeconds: 30, series: [{ key: 'flowTemperature', unit: '°C', source: 'simulator', aggregation: 'mean', points: [
    { time: from, value: 30, quality: 'valid', samples: 1 },
    { time: new Date(Date.parse(from) + 30000).toISOString(), value: null, quality: 'unknown', samples: 0 },
    { time: new Date(Date.parse(from) + 60000).toISOString(), value: 35, quality: 'valid', samples: 1 }
  ] }] } }); });
  await page.goto('/'); await openOverview(page);
  const path = page.locator('.history-chart path[stroke="#a63b15"][fill="none"]').first();
  await expect(path).toHaveAttribute('d', /M/);
  const d = await path.getAttribute('d');
  expect(d?.match(/M/g)).toHaveLength(2);
  expect(d).not.toContain('L');
});


test('state timelines show stable colors and enum labels inside duration bars', async ({ page }, info) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.route('**/api/v1/history/intervals?*', async route => {
    const keys = new URL(route.request().url()).searchParams.get('keys')!.split(',');
    if (!keys.includes('heatpumpState')) return route.continue();
    await route.fulfill({ json: { from: '2026-09-20T10:00:00Z', to: '2026-09-20T11:00:00Z', bucketSeconds: 900,
      series: keys.map(key => ({ key, unit: 'enum', source: 'simulator', aggregation: 'stableState',
        points: [0, 1, null, 1].map((value, i) => ({ time: `2026-09-20T10:${String(i * 15).padStart(2, '0')}:00Z`, value, quality: value === null ? 'unknown' : 'valid', samples: value === null ? 0 : 30 })) })) } });
  });
  await page.goto('/'); await openOverview(page);
  await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  await page.locator('[data-history-kind="state"][aria-label="Wärmepumpe"]').getByLabel('Von (UTC)').fill('2026-09-20T10:00');
  await page.locator('[data-history-kind="state"][aria-label="Wärmepumpe"]').getByLabel('Bis (UTC)').fill('2026-09-20T11:00');
  await page.locator('[data-history-kind="state"][aria-label="Wärmepumpe"]').getByRole('button', { name: 'Zeitraum anzeigen' }).click();
  await expect(page.locator('.state-timeline')).toHaveCount(9);
  const pump = page.locator('.state-timeline').filter({ has: page.getByRole('heading', { name: 'Wärmepumpe', exact: true }) });
  await expect(pump.locator('svg text').filter({ hasText: 'Aus (0)' })).toBeVisible();
  await expect(pump.locator('svg text').filter({ hasText: 'Ein (1)' })).toHaveCount(2);
  const off = pump.locator('svg path[fill="#526277"]');
  const on = pump.locator('svg path[fill="#17633d"]');
  await expect(off).toHaveCount(1); await expect(on).toHaveCount(2);
  const boxes = await Promise.all([off, on.nth(0), on.nth(1)].map(l => l.boundingBox()));
  expect(boxes[1]!.x).toBeGreaterThan(boxes[0]!.x);
  expect(Math.abs(boxes[1]!.width - boxes[0]!.width)).toBeLessThan(2);
  expect(boxes[2]!.x - boxes[1]!.x).toBeGreaterThan(boxes[1]!.width * 1.8);
  await pump.getByText('Zustandsintervalle · Wärmepumpe', { exact: true }).click();
  await expect(pump.locator('tbody tr')).toHaveCount(3);
  await expect(pump.locator('tbody')).toContainText('900 s');
  await page.locator('.state-timeline').last().screenshot({ path: info.outputPath('state-timeline.png') });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  expect(errors).toEqual([]);
});

async function mockTemperatureHistory(page: import('./coverage-fixture').Page, count: number) {
  await page.route('**/api/v1/history?*', async route => {
    const q = new URL(route.request().url()).searchParams;
    const start = Date.parse(q.get('from')!);
    const step = (Date.parse(q.get('to')!) - start) / count;
    const keys = ['flowTemperature', 'returnTemperature', 'outsideTemperature', 'indoorTemperature', 'dhwTemperature'];
    await route.fulfill({ json: { from: q.get('from'), to: q.get('to'), bucketSeconds: step / 1000,
      series: keys.map((key, j) => ({ key, unit: '°C', source: 'simulator', aggregation: 'mean',
        points: Array.from({ length: count }, (_, i) => ({ time: new Date(start + i * step).toISOString(), value: 20 + j * 5 + Math.sin(i / 100), quality: 'valid', samples: 1 })) })) } });
  });
}

test('failed chart download leaves navigation usable', async ({ page }) => {
  await mockTemperatureHistory(page, 10);
  await page.route('**/assets/ChartFrame-*.js', route => route.abort());
  await page.goto('/');
  await openOverview(page);
  await expect(page.getByRole('alert').getByRole('button', { name: 'Neu laden' }).first()).toBeVisible();
  await page.getByRole('button', { name: 'Ereignisse', exact: true }).click();
  await expect(page.getByRole('navigation')).toBeVisible();
});

test('ECharts renders the maximum history response and disposes charts on navigation', async ({ page }, info) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await mockTemperatureHistory(page, 4000);
  const started = Date.now();
  await page.goto('/'); await openOverview(page);
  await expect(page.locator('.history-chart svg')).toBeVisible();
  await expect(page.locator('.history-chart path[stroke="#0964d8"][fill="none"]').first()).toHaveAttribute('d', /L/);
  await info.attach('render-duration', { body: `${Date.now() - started} ms until visible; simulated 20,000 points`, contentType: 'text/plain' });
  await page.locator('.history-panel').screenshot({ path: info.outputPath('temperature-20000.png') });
  for (let i = 0; i < 3; i++) {
    await page.getByRole('button', { name: 'Ereignisse', exact: true }).click();
    await expect(page.locator('.echarts-for-react')).toHaveCount(0);
    await page.getByRole('button', { name: 'Übersicht', exact: true }).click();
    await expect(page.locator('.history-chart svg')).toHaveCount(1);
  }
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  expect(errors).toEqual([]);
});

test('overview omits controls and indoor target remains on control page', async ({ page }, testInfo) => {
  await page.goto('/'); await openOverview(page);
  await expect(page.locator('.control-panel, .mobile-current, .dhwTargetTemperature, .dhwHeatDelta')).toHaveCount(0);
  await expect(page.locator('.temperature-grid .dhwTemperature')).toBeVisible();
  await page.getByRole('button', { name: 'Steuerung', exact: true }).click();
  const indoor = page.getByRole('region', { name: 'Innen – nur lesen' });
  await expect(indoor.locator('article h3')).toHaveText(['Innen-Soll', 'Innen']);
  await expect(indoor.getByRole('article', { name: 'Innen-Soll', exact: true })).toContainText('22 °C');
  await expect(indoor.getByRole('article', { name: 'Innen', exact: true })).toContainText('21,5 °C');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await page.screenshot({ path: testInfo.outputPath('innen-soll-steuerung.png'), fullPage: true });
});


test('temperature axes use multiples of five across negative, constant and wide ranges', async ({ page }) => {
  let values = [-7.3, 34.5];
  await page.route('**/api/v1/history?*', route => route.fulfill({ json: {
    from: '2026-09-19T10:00:00Z', to: '2026-09-19T11:00:00Z', bucketSeconds: 30,
    series: [{ key: 'flowTemperature', unit: '°C', source: 'simulator', aggregation: 'mean',
      points: values.map((value, i) => ({ time: '2026-09-19T10:0' + i + ':00Z', value, quality: 'valid', samples: 1 })) }]
  } }));
  for (const range of [[-7.3, 34.5], [20, 20], [-40, 100]]) {
    values = range;
    await page.goto('/'); await openOverview(page);
    const labels = page.locator('[data-history-kind="temperature"] .history-chart svg text').filter({ hasText: /^-?\d+,\d{2}$/ });
    await expect(labels.first()).toBeVisible();
    const ticks = (await labels.allTextContents()).map(label => Number(label.replace(',', '.')));
    expect(ticks.length).toBeGreaterThan(1);
    expect(ticks.length).toBeLessThanOrEqual(10);
    expect(ticks.every(t => Number.isInteger(t) && t % 5 === 0)).toBeTruthy();
    expect(Math.min(...ticks)).toBeLessThanOrEqual(Math.min(...range));
    expect(Math.max(...ticks)).toBeGreaterThanOrEqual(Math.max(...range));
  }
});

test('history presets and calendar work on overview and history', async ({ page }, testInfo) => {
  await page.goto('/'); await openOverview(page);
  for (const tab of ['Übersicht', 'Verlauf']) {
    await page.getByRole('button', { name: tab, exact: true }).click();
    for (const hours of [1, 4]) {
      const response = page.waitForResponse(r => {
        if (!r.url().includes('/api/v1/history?')) return false;
        const q = new URL(r.url()).searchParams;
        return Date.parse(q.get('to')!) - Date.parse(q.get('from')!) === hours * 3600000;
      });
      await page.locator('[data-history-kind="temperature"]').getByRole('button', { name: hours + ' h', exact: true }).click();
      expect((await response).ok()).toBeTruthy();
      await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: hours + ' h', exact: true })).toHaveAttribute('aria-pressed', 'true');
    }
    await page.locator('[data-history-kind="temperature"]').getByLabel('Von (UTC)', { exact: true }).fill('2026-09-18T10:00');
    await page.locator('[data-history-kind="temperature"]').getByLabel('Bis (UTC)', { exact: true }).fill('2026-09-18T14:00');
    const response = page.waitForResponse(r => {
      if (!r.url().includes('/api/v1/history?')) return false;
      const q = new URL(r.url()).searchParams;
      return q.get('from') === '2026-09-18T10:00:00.000Z' && q.get('to') === '2026-09-18T14:00:00.000Z';
    });
    await page.locator('[data-history-kind="temperature"]').getByRole('button', { name: 'Zeitraum anzeigen', exact: true }).click();
    expect((await response).ok()).toBeTruthy();
    await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: '4 h', exact: true })).toHaveAttribute('aria-pressed', 'false');
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
    await page.screenshot({ path: testInfo.outputPath('calendar-' + tab + '.png'), fullPage: true });
    await page.locator('[data-history-kind="temperature"]').getByRole('button', { name: '1 h', exact: true }).click();
    await expect(page.locator('[data-history-kind="temperature"]').getByRole('button', { name: '1 h', exact: true })).toHaveAttribute('aria-pressed', 'true');
  }
});


test('plant status shows counters valve pressure and distinct icons', async ({ page }, testInfo) => {
  await page.goto('/'); await openOverview(page);
  const panel = page.getByRole('region', { name: 'Anlagenstatus', exact: true });
  for (const [label, value] of [['Betriebsstunden', '12.345 h'], ['Betriebszähler', '2.345'], ['3-Wege-Ventil', 'Raumheizung'], ['Wasserdruck', '1,60 bar']]) {
    const card = panel.getByRole('article', { name: label, exact: true });
    await expect(card.locator('.value')).toHaveText(value);
    await expect(card).toContainText('Aktuell');
    await expect(card.locator('svg')).toBeVisible();
    await expect(card.locator('svg')).toHaveAttribute('aria-hidden', 'true');
  }
  expect(new Set(await panel.locator('.operationsHours svg, .operationsCounter svg, .threeWayValveState svg, .waterPressure svg').evaluateAll(icons => icons.map(i => i.innerHTML))).size).toBe(4);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  await panel.screenshot({ path: testInfo.outputPath('anlagenstatus.png') });
  if (testInfo.project.name === 'desktop') {
    await page.setViewportSize({ width: 1920, height: 1080 });
    await panel.screenshot({ path: testInfo.outputPath('anlagenstatus-wide.png') });
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  }
});


test('events display captured values on overview and events page', async ({ page }) => {
  await page.goto('/'); await openOverview(page);
  await expect(page.getByRole('article', { name: 'Wasserdruck', exact: true }).locator('.value')).toHaveText('1,60 bar');
  await page.route('**/api/v1/events*', route => route.fulfill({ json: { items: [
    { id: 3, time: '2026-09-19T10:00:00Z', kind: 'quality', key: 'waterPressure', message: 'Datenqualität: Valid · Wert: 1,60 bar', source: 'simulator' },
    { id: 2, time: '2026-09-19T10:00:00Z', kind: 'state', key: 'threeWayValveState', message: 'Beobachteter Zustand: Warmwasser (1)', source: 'simulator' },
    { id: 1, time: '2026-09-19T10:00:00Z', kind: 'quality', key: 'flowTemperature', message: 'Datenqualität: Unknown · Wert: —', source: 'simulator' }
  ], nextCursor: null } }));
  await page.reload(); await openOverview(page);
  for (const tab of ['Übersicht', 'Ereignisse']) {
    await page.getByRole('button', { name: tab, exact: true }).click();
    const events = page.getByRole('region', { name: 'Gespeicherte Ereignisse', exact: true });
    await expect(events).toContainText('Aktuell · Wert: 1,60 bar');
    await expect(events).toContainText('Warmwasser (1)');
    await expect(events).toContainText('Unbekannt · Wert: —');
  }
});


test('pressure history has its own scale units gaps and independent time range', async ({ page }) => {
  const requests: URLSearchParams[] = [];
  await page.route('**/api/v1/history?*', async route => {
    const q = new URL(route.request().url()).searchParams;
    if (q.get('keys') !== 'waterPressure') return route.continue();
    requests.push(q);
    const start = Date.parse(q.get('from')!);
    await route.fulfill({ json: { from: q.get('from'), to: q.get('to'), bucketSeconds: 30, series: [
      { key: 'waterPressure', unit: 'bar', source: 'simulator', aggregation: 'mean', points: [1.6, null, 1.65].map((value, i) => ({ time: new Date(start + i * 30000).toISOString(), value, quality: value === null ? 'unknown' : 'valid', samples: value === null ? 0 : 1 })) }
    ] } });
  });
  await page.goto('/'); await openOverview(page);
  await expect(page.getByRole('region', { name: 'Wasserdruckverlauf', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Wasserdruckverlauf', exact: true });
  await expect(panel.locator('svg')).toBeVisible();
  await expect(panel).toContainText('Wasserdruck (bar)');
  const pressurePath = panel.locator('path[stroke="#0964d8"][fill="none"]').first();
  await expect(pressurePath).toHaveAttribute('d', /M/);
  expect((await pressurePath.getAttribute('d'))?.match(/M/g)).toHaveLength(2);
  const pressureTicks = panel.locator('svg text').filter({ hasText: /^\d+,\d{2}$/ });
  expect(await pressureTicks.count()).toBeGreaterThan(1);
  await panel.getByText('Wertetabelle (letzte 20 Intervalle je Reihe)', { exact: true }).click();
  await expect(panel.locator('table')).toContainText('1,60 bar');
  await expect(panel.locator('table')).toContainText('1,65 bar');
  await panel.getByRole('button', { name: '1 h', exact: true }).click();
  await expect.poll(() => requests.some(q => Date.parse(q.get('to')!) - Date.parse(q.get('from')!) === 3600000)).toBeTruthy();
  await expect(panel.getByRole('button', { name: 'CSV exportieren' })).toBeEnabled();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});


test('M3d equal plant cards, warm water order and responsive layout', async ({ page }, info) => {
  await page.goto('/'); await openOverview(page);
  await expect(page.locator('.pumpSpeed .value')).toHaveText('1.750 U/min');
  await expect(page.locator('.fanSpeed .value')).toHaveText('650 U/min');
  await expect(page.locator('.compressorCurrent .value')).toHaveText('4,4 A');
  await expect(page.locator('.highPressure .value')).toHaveText('10,2 kgf/cm²');
  await expect(page.getByRole('article', { name: 'Pumpendrehzahl 1.750 Umdrehungen pro Minute · Aktuell', exact: true })).toBeVisible();
  await expect(page.locator('.plant-panel .dhwTemperature')).toHaveCount(0);
  await expect(page.locator('.temperature-grid .indoorTemperature + .dhwTemperature')).toHaveCount(1);
  await expect(page.locator('.dhwTemperature')).toHaveCount(1);
  await expect(page.locator('.dhwTemperature .value')).toContainText('48,2 °C /');
  await expect(page.locator('.plant-grid > article h3')).toHaveText(['Verdichter', 'Durchfluss', 'COP · HeishaMon', 'Pumpendrehzahl', 'Ventilatordrehzahl', 'Verdichterstrom', 'Hochdruck', 'Betriebsstunden', 'Betriebszähler', '3-Wege-Ventil', 'Wasserdruck', 'Heizen elektrisch', 'Heizen thermisch', 'Warmwasser elektrisch', 'Warmwasser thermisch']);
  await expect(page.locator('.plant-grid')).toHaveCount(1);
  for (const width of [1920, 1440, 1024, 768, 390, 320]) {
    await page.setViewportSize({ width, height: 1000 });
    const boxes = await page.locator('.plant-grid > article').evaluateAll(cards => cards.map(c => {
      const r = c.getBoundingClientRect();
      return { width: r.width, height: r.height, overflow: c.scrollWidth > c.clientWidth };
    }));
    expect(boxes.every(b => Math.abs(b.width - boxes[0].width) < 1 && Math.abs(b.height - boxes[0].height) < 1 && !b.overflow)).toBeTruthy();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
    const inside = await page.locator('.temperature-grid .indoorTemperature').boundingBox();
    const water = await page.locator('.temperature-grid .dhwTemperature').boundingBox();
    if (width > 650) { expect(water!.y).toBe(inside!.y); expect(water!.x).toBeGreaterThan(inside!.x); }
    await page.locator('.overview-main').screenshot({ path: info.outputPath('m3d-' + width + '.png') });
  }
});

test('M3d technical history uses selected metric, units, gaps and CSV', async ({ page }) => {
  await page.route('**/api/v1/history?*', async route => {
    const q = new URL(route.request().url()).searchParams;
    const key = q.get('keys')!;
    const values: Record<string, [number, string]> = { pumpSpeed: [1750, 'U/min'], fanSpeed: [0, 'U/min'], compressorCurrent: [4.44, 'A'], highPressure: [10.24, 'kgf/cm²'] };
    if (!(key in values)) return route.continue();
    const [value, unit] = values[key];
    await route.fulfill({ json: { from: q.get('from'), to: q.get('to'), bucketSeconds: 30, series: [{ key, unit, source: 'simulator', aggregation: 'mean', points: [value, null, value].map((value, i) => ({ time: new Date(Date.parse(q.get('from')!) + i * 30000).toISOString(), value, quality: value === null ? 'stale' : 'valid', samples: value === null ? 0 : 1 })) }] } });
  });
  await page.goto('/'); await openOverview(page); await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  const panel = page.getByRole('region', { name: 'Technische Anlagenwerte', exact: true });
  for (const [key, label, unit] of [['pumpSpeed', 'Pumpendrehzahl', 'U/min'], ['fanSpeed', 'Ventilatordrehzahl', 'U/min'], ['compressorCurrent', 'Verdichterstrom', 'A'], ['highPressure', 'Hochdruck', 'kgf/cm²']]) {
    await panel.getByRole('combobox', { name: 'Messwert', exact: true }).selectOption(key);
    await expect(panel.locator('.chart-legend')).toContainText(label + ' (' + unit + ')');
    const color = { pumpSpeed: '#0964d8', fanSpeed: '#247642', compressorCurrent: '#784ac2', highPressure: '#a63b15' }[key];
    const line = panel.locator(`path[stroke="${color}"][fill="none"]`).first();
    await expect(line).toHaveAttribute('d', /M/);
    expect((await line.getAttribute('d'))?.match(/M/g)).toHaveLength(2);
    const response = page.waitForResponse(r => r.url().includes('/api/v1/export.csv?') && new URL(r.url()).searchParams.get('keys') === key);
    await panel.getByRole('button', { name: 'CSV exportieren' }).click();
    expect((await response).ok()).toBeTruthy();
  }
});


test('M3d zero and malformed values remain honest and widths stable', async ({ page, request }) => {
  const snapshot = await (await request.get('/api/v1/snapshot')).json();
  const technical = ['pumpSpeed', 'fanSpeed', 'compressorCurrent', 'highPressure'];
  let mode = 'zero';
  await page.route('**/api/v1/snapshot', route => route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER, values: snapshot.values.map((v: { key: string }) => technical.includes(v.key) ? { ...v, value: mode === 'zero' ? 0 : mode === 'invalid' ? 'NaN' : null, quality: mode === 'invalid' ? 'invalid' : mode === 'missing' ? 'unknown' : 'valid' } : v) } }));
  let widths: number[] = [];
  for (mode of ['zero', 'invalid', 'missing']) {
    await page.goto('/'); await openOverview(page);
    for (const key of technical) {
      const card = page.locator('.plant-grid .' + key);
      await expect(card).toContainText(mode === 'zero' ? 'Aktuell' : mode === 'invalid' ? 'Ungültig' : 'Unbekannt');
      await expect(card.locator('.value')).toContainText(mode === 'zero' ? '0' : '—');
      await expect(card).not.toContainText(/NaN|null|undefined/);
    }
    const current = await page.locator('.plant-grid > article').evaluateAll(cards => cards.map(c => c.getBoundingClientRect().width));
    if (widths.length) expect(current).toEqual(widths); else widths = current;
  }
});


test('version and operating label come from system response', async ({ page, request }) => {
  const system = await (await request.get('/api/v1/system')).json();
  await page.route('**/api/v1/system', route => route.fulfill({ json: { ...system, appVersion: '9.8.7', source: 'mqtt', readOnly: false, capabilities: ['liveCommands', 'heatingCurveCommands'] } }));
  await page.goto('/');
  await expect(page.locator('.page-heading')).toContainText('Version 9.8.7 · Lokaler Bedienbetrieb');
  await expect(page.locator('.control-panel, .mobile-current')).toHaveCount(0);
});


test('power tiles show existing electrical and thermal readings including zero', async ({ page }) => {
  await page.goto('/'); await openOverview(page);
  for (const [key,label,value] of [['heatPowerConsumption','Heizen elektrisch','850 W'],['heatPowerProduction','Heizen thermisch','3.400 W'],['dhwPowerConsumption','Warmwasser elektrisch','0 W'],['dhwPowerProduction','Warmwasser thermisch','0 W']]) {
    const tile=page.locator('.plant-grid .'+key);
    await expect(tile.locator('h3')).toHaveText(label);
    await expect(tile.locator('.value')).toHaveText(value);
    await expect(tile).toContainText('Aktuell');
  }
});

test('card order supports keyboard, persistent reload and independent groups', async ({ page }) => {
  await page.goto('/'); await openOverview(page); await page.getByRole('button',{name:'Kacheln anordnen',exact:true}).click();
  const handle=page.getByRole('button',{name:'Vorlauf verschieben',exact:true});
  await handle.focus();await page.keyboard.press('ArrowRight');
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
  await expect(handle).toBeFocused();
  const powerIndex = await page.locator('.plant-grid > article').evaluateAll(nodes => nodes.findIndex(el => el.getAttribute('data-sort-key') === 'heatPowerConsumption'));
  const errorIndex = await page.locator('.plant-details > article').evaluateAll(nodes => nodes.findIndex(el => el.getAttribute('data-sort-key') === 'activeError'));
  expect(powerIndex).toBeGreaterThan(0); expect(errorIndex).toBeGreaterThan(0);
  await page.getByRole('button',{name:'Heizen elektrisch nach vorne',exact:true}).click();
  await expect(page.locator('.plant-grid > article').nth(powerIndex - 1)).toHaveClass(/heatPowerConsumption/);
  await page.getByRole('button',{name:'Fehlerstatus nach vorne',exact:true}).click();
  await expect(page.locator('.plant-details > article').nth(errorIndex - 1)).toHaveClass(/activeError/);
  await page.reload(); await openOverview(page);
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
  await expect(page.locator('.plant-grid > article').nth(powerIndex - 1)).toHaveClass(/heatPowerConsumption/);
  await expect(page.locator('.plant-details > article').nth(errorIndex - 1)).toHaveClass(/activeError/);
  await page.getByRole('button',{name:'Verlauf',exact:true}).click();await page.getByRole('button',{name:'Übersicht',exact:true}).click();
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
});

test('mouse dragging commits on drop and Escape cancels', async ({ page }, info) => {
  await page.setViewportSize({width:1280,height:1600});await page.goto('/'); await openOverview(page);
  await page.getByRole('button',{name:'Kacheln anordnen',exact:true}).click();
  const source=page.getByRole('button',{name:'Vorlauf verschieben',exact:true});
  const destination=page.locator('.temperature-grid .returnTemperature');
  await source.scrollIntoViewIfNeeded();
  const a=(await source.boundingBox())!,b=(await destination.boundingBox())!;
  await page.mouse.move(a.x+a.width/2,a.y+a.height/2);await page.mouse.down();await page.mouse.move(b.x+b.width/2,b.y+b.height/2,{steps:8});
  await expect(destination).toHaveClass(/sort-target/);
  await page.keyboard.press('Escape');await page.mouse.up();
  await expect(page.locator('.temperature-grid > article').first()).toHaveClass(/flowTemperature/);
  await page.mouse.move(a.x+a.width/2,a.y+a.height/2);await page.mouse.down();await page.mouse.move(b.x+b.width/2,b.y+b.height/2,{steps:8});await page.mouse.up();
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
  await page.screenshot({path:info.outputPath('sortable-overview.png'),fullPage:true});
});

test('invalid saved keys are removed and new cards are appended', async ({ page }) => {
  await page.addInitScript(()=>localStorage.setItem('heishamon-cockpit.overview-order.v1',JSON.stringify({temperatures:['dhwTemperature','unknown','dhwTemperature'],plant:['waterPressure']})));
  await page.goto('/'); await openOverview(page);
  await expect(page.locator('.temperature-grid > article').first()).toHaveClass(/dhwTemperature/);
  await expect(page.locator('.temperature-grid > article')).toHaveCount(6);
  await expect(page.locator('.plant-grid > article').first()).toHaveClass(/waterPressure/);
  await expect(page.locator('.plant-grid > article')).toHaveCount(15);
  await expect(page.locator('.plant-grid .heishamonCop')).toHaveCount(1);
  await expect(page.locator('.plant-grid .heatPowerConsumption')).toHaveCount(1);
});

test('unavailable persistent storage reports session-only sorting', async ({ page }) => {
  await page.addInitScript(()=>{ Storage.prototype.setItem=()=>{throw new DOMException('blocked','QuotaExceededError');}; });
  await page.goto('/'); await openOverview(page);await page.getByRole('button',{name:'Kacheln anordnen',exact:true}).click();
  await page.getByRole('button',{name:'Vorlauf nach hinten',exact:true}).click();
  await expect(page.getByRole('alert')).toContainText('nur für diese Sitzung');
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
});


test('touch dragging reorders cards on mobile', async ({ page, context }, info) => {
  test.skip(info.project.name!=='mobile','Touch device only');
  await page.goto('/'); await openOverview(page);await page.getByRole('button',{name:'Kacheln anordnen',exact:true}).click();
  const source=page.getByRole('button',{name:'Vorlauf verschieben',exact:true});
  await source.evaluate(el => el.scrollIntoView({block:'center'}));
  const destination = page.locator('.temperature-grid .returnTemperature');
  const beforeScroll = (await destination.boundingBox())!;
  // Keep the entire gesture inside the viewport and outside the autoscroll edge.
  await page.evaluate(end => window.scrollBy(0, Math.max(0, end - (innerHeight - 80))), beforeScroll.y + Math.min(70, beforeScroll.height / 2));
  const a=(await source.boundingBox())!,b=(await destination.boundingBox())!;
  const client=await context.newCDPSession(page);
  const x=a.x+a.width/2,y=a.y+a.height/2,tx=b.x+b.width/2,ty=b.y+Math.min(70,b.height/2);
  expect(await page.evaluate(({x,y}) => document.elementFromPoint(x,y)?.closest('[data-sort-key]')?.getAttribute('data-sort-key'), {x,y})).toBe('flowTemperature');
  expect(await page.evaluate(({x,y}) => document.elementFromPoint(x,y)?.closest('[data-sort-key]')?.getAttribute('data-sort-key'), {x:tx,y:ty})).toBe('returnTemperature');
  await client.send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x,y}]});
  for(let i=1;i<=8;i++)await client.send('Input.dispatchTouchEvent',{type:'touchMove',touchPoints:[{x:x+(tx-x)*i/8,y:y+(ty-y)*i/8}]});
  await client.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
  await page.reload(); await openOverview(page);await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
});

test('saved order survives browser process restart', async ({ baseURL }, info) => {
  test.skip(info.project.name!=='desktop','One persistent browser restart is sufficient');
  const directory=mkdtempSync(join(tmpdir(),'cockpit-layout-'));
  let browserContext=await chromium.launchPersistentContext(directory,{headless:true,channel:'chromium'});
  try {
    let page=await browserContext.newPage();await page.goto(baseURL!); await openOverview(page);
    await page.getByRole('button',{name:'Kacheln anordnen',exact:true}).click();
    await page.getByRole('button',{name:'Warmwasser nach vorne',exact:true}).click();
    await expect(page.locator('.temperature-grid > article').nth(4)).toHaveClass(/dhwTemperature/);
    await browserContext.close();
    browserContext=await chromium.launchPersistentContext(directory,{headless:true,channel:'chromium'});
    page=await browserContext.newPage();await page.goto(baseURL!); await openOverview(page);
    await expect(page.locator('.temperature-grid > article').nth(4)).toHaveClass(/dhwTemperature/);
  } finally {await browserContext.close();rmSync(directory,{recursive:true,force:true});}
});

test('control cards reorder independently and persist without moving the final panel', async ({ page }) => {
  await page.goto('/'); await openOverview(page);
  await page.getByRole('button', {name:'Kacheln anordnen',exact:true}).click();
  await page.getByRole('button', {name:'Vorlauf nach hinten',exact:true}).click();
  await page.getByRole('button', {name:'Steuerung',exact:true}).click();
  const toggle=page.getByRole('button', {name:'Kacheln anordnen',exact:true});
  await expect(toggle).toHaveAttribute('aria-pressed','false');
  await toggle.click();
  const cards=page.locator('.control-status-grid > [data-sort-key]');
  await expect(cards).toHaveCount(7);
  const handle=page.getByRole('button', {name:'Betriebsart verschieben',exact:true});
  await handle.focus(); await page.keyboard.press('ArrowRight');
  await expect(cards.nth(1)).toHaveAttribute('data-sort-key','mode');
  await expect(handle).toBeFocused();
  await page.getByRole('button', {name:'Sterilisation nach vorne',exact:true}).click();
  await expect(cards.nth(5)).toHaveAttribute('data-sort-key','sterilization');
  await expect(page.locator('.control-page > :last-child [data-sort-key]')).toHaveCount(0);
  await expect(page.locator('.control-page > :last-child .sort-controls')).toHaveCount(0);
  await page.getByRole('button', {name:'Anordnung fertig',exact:true}).click();
  await expect(page.locator('.control-status-grid .sort-controls')).toHaveCount(0);
  await page.reload(); await openOverview(page);
  await expect(page.locator('.temperature-grid > article').nth(1)).toHaveClass(/flowTemperature/);
  await page.getByRole('button', {name:'Steuerung',exact:true}).click();
  await expect(cards.nth(1)).toHaveAttribute('data-sort-key','mode');
  await expect(cards.nth(5)).toHaveAttribute('data-sort-key','sterilization');
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth)).toBeTruthy();
});

test('control cards support pointer dragging on desktop and touch', async ({ page, context }, info) => {
  await page.goto('/');
  await page.getByRole('button', {name:'Steuerung',exact:true}).click();
  await page.getByRole('button', {name:'Kacheln anordnen',exact:true}).click();
  const source=page.getByRole('button', {name:'Betriebsart verschieben',exact:true});
  await source.evaluate(el=>el.scrollIntoView({block:'center'}));
  const a=(await source.boundingBox())!;
  const b=(await page.locator('.control-status-grid > [data-sort-key="indoor"]').boundingBox())!;
  const x=a.x+a.width/2,y=a.y+a.height/2,tx=b.x+b.width/2,ty=b.y+30;
  if(info.project.name==='mobile') {
    const client=await context.newCDPSession(page);
    await client.send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x,y}]});
    for(let i=1;i<=8;i++)await client.send('Input.dispatchTouchEvent',{type:'touchMove',touchPoints:[{x:x+(tx-x)*i/8,y:y+(ty-y)*i/8}]});
    await client.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
  } else {
    await page.mouse.move(x,y);await page.mouse.down();await page.mouse.move(tx,ty,{steps:8});await page.mouse.up();
  }
  await expect(page.locator('.control-status-grid > [data-sort-key]').nth(1)).toHaveAttribute('data-sort-key','mode');
  await page.screenshot({path:info.outputPath('sortable-control.png'),fullPage:true});
});


test('Vorlauf, Rücklauf und Spreizung zeigen exakt zwei Nachkommastellen', async ({ page }) => {
  await page.goto('/'); await openOverview(page);
  await expect(page.getByRole('article', { name: 'Vorlauf', exact: true }).locator('.value')).toHaveText('34,50 °C / 29,00 °C');
  await expect(page.getByRole('article', { name: 'Rücklauf', exact: true }).locator('.value')).toHaveText('30,00 °C');
  await expect(page.getByRole('article', { name: 'Spreizung', exact: true }).locator('.value')).toHaveText('4,50 K / 5,00 K');
});


test('alternative power settings submit both Shelly channels and preserve them when disabled', async ({ page }, info) => {
  await mockAdminSettings(page);
  let values = { plantName: 'Test plant', retentionDays: 700, revision: 0,
    alternativePower: { enabled: false, heatpump: { topic: '', payloadPath: '' }, heater: { topic: '', payloadPath: '' } } };
  await page.route('**/api/v1/settings', async route => {
    if (route.request().method() === 'POST') {
      values = { ...route.request().postDataJSON(), revision: values.revision + 1 };
      return route.fulfill({ json: values });
    }
    return route.fulfill({ json: { values, enabled: true, source: 'simulator', sampleSeconds: 5, activeRetentionDays: 700, restartRequired: false } });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Leistungsdaten', exact: true }).click();
  const checkbox = page.getByRole('switch', { name: 'Alternative Leistungsdaten verwenden', exact: true });
  await checkbox.check();
  const hp = page.getByRole('group', { name: 'Wärmepumpe elektrisch', exact: true });
  const heater = page.getByRole('group', { name: 'Heizstab elektrisch', exact: true });
  for (const group of [hp, heater]) await group.getByLabel('MQTT-Topic', { exact: true }).fill('waermepumpe/events/rpc');
  await hp.getByLabel('Payload-Pfad', { exact: true }).fill('$.params["em:0"].c_act_power');
  await heater.getByLabel('Payload-Pfad', { exact: true }).fill('$.params["em:0"].a_act_power');
  await checkbox.locator('..').locator('..').screenshot({ path: info.outputPath('alternative-power-settings.png') });
  await page.getByRole('button', { name: 'Leistungsdaten speichern', exact: true }).click();
  await expect.poll(() => values.alternativePower.enabled).toBe(true);
  expect(values.alternativePower.heatpump).toEqual({ topic: 'waermepumpe/events/rpc', payloadPath: '$.params["em:0"].c_act_power' });
  expect(values.alternativePower.heater).toEqual({ topic: 'waermepumpe/events/rpc', payloadPath: '$.params["em:0"].a_act_power' });
  await checkbox.uncheck();
  await page.getByRole('button', { name: 'Leistungsdaten speichern', exact: true }).click();
  await expect.poll(() => values.alternativePower.enabled).toBe(false);
  expect(values.alternativePower.heatpump.topic).toBe('waermepumpe/events/rpc');
});

test('alternative meter tiles reuse history dialogs and leave the HeishaMon COP tile unchanged', async ({ page }, info) => {
  await page.route('**/api/v1/snapshot', async route => {
    const snapshot = await (await route.fetch()).json();
    const readings = { alternativePowerEnabled: 1, alternativeHeatpumpPower: 850, alternativeHeaterPower: 0 };
    await route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER,
      values: [...snapshot.values.filter((v: { key: string }) => !(v.key in readings)), ...Object.entries(readings).map(([key, value]) => ({
        key, value, unit: key === 'alternativePowerEnabled' ? '' : 'W', quality: 'valid', receivedAtUtc: new Date().toISOString(), retained: false, sourceKind: 'simulator'
      }))] } });
  });
  await page.goto('/'); await openOverview(page);
  const panel = page.getByRole('region', { name: 'Anlagenstatus', exact: true });
  await expect(panel.getByRole('article', { name: 'COP · HeishaMon', exact: true })).toContainText('Aus HeishaMon-Extra-Leistung berechnet');
  const hp = panel.getByRole('article', { name: 'Wärmepumpe elektrisch', exact: true });
  await expect(hp).toContainText('850');
  await expect(panel.getByRole('article', { name: 'Heizstab elektrisch', exact: true })).toContainText('0');
  await hp.screenshot({ path: info.outputPath('alternative-power-tile.png') });
  const response = page.waitForResponse(r => r.url().includes('/api/v1/history?') && new URL(r.url()).searchParams.get('keys') === 'alternativeHeatpumpPower');
  await hp.getByRole('button').click();
  expect((await response).status()).toBe(200);
  await expect(page.getByRole('dialog').getByRole('heading', { name: 'Wärmepumpe elektrisch – Diagramm', exact: true })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('settings sections save independently and preserve unsaved drafts', async ({ page }, info) => {
  await mockAdminSettings(page);
  let values = { plantName: 'Saved plant', retentionDays: 700, revision: 0, enableRelaySwitching: false,
    alternativePower: { enabled: false, heatpump: { topic: 'meter/power', payloadPath: '' }, heater: { topic: 'heater/power', payloadPath: '' } } };
  const saves: typeof values[] = [];
  await page.route('**/api/v1/settings', async route => {
    if (route.request().method() === 'POST') {
      const body = route.request().postDataJSON();
      expect(body.revision).toBe(values.revision);
      saves.push(body); values = { ...body, revision: values.revision + 1 };
      return route.fulfill({ json: values });
    }
    return route.fulfill({ json: { values, enabled: true, source: 'simulator', sampleSeconds: 5, activeRetentionDays: 700, restartRequired: false } });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await expect(page.getByRole('tab', { selected: true })).toHaveText('Anlage & Daten');
  await page.getByLabel('Anlagenname', { exact: true }).fill('Unsaved plant');
  await page.getByLabel('Aufzeichnungsintervall in Sekunden', { exact: true }).fill('60');
  const csvLimit = page.getByLabel('Maximale CSV-Zeilen', { exact: true });
  await expect(csvLimit).toHaveValue('100000');
  await expect(csvLimit).toHaveAttribute('max', '100000000');
  expect(await csvLimit.evaluate(input => !!(input.compareDocumentPosition(document.querySelector('[aria-label="Tagesverlauf unvollständig ab"]')!) & Node.DOCUMENT_POSITION_FOLLOWING))).toBeTruthy();
  await csvLimit.fill('100000000');
  await page.getByRole('tab', { name: 'Leistungsdaten', exact: true }).click();
  await page.getByRole('switch', { name: 'Alternative Leistungsdaten verwenden', exact: true }).check();
  await page.getByRole('tab', { name: 'Steuerung & Relais', exact: true }).click();
  await page.getByRole('switch', { name: 'Relaisschaltung aktivieren', exact: true }).check();
  await page.getByRole('button', { name: 'Relais-Einstellung speichern', exact: true }).click();
  await expect.poll(() => saves.length).toBe(1);
  expect(saves[0]).toMatchObject({ plantName: 'Saved plant', enableRelaySwitching: true, alternativePower: { enabled: false } });
  await page.getByRole('tab', { name: 'Anlage & Daten', exact: true }).click();
  await expect(page.getByLabel('Anlagenname', { exact: true })).toHaveValue('Unsaved plant');
  await page.getByRole('button', { name: 'Einstellungen speichern', exact: true }).click();
  await expect.poll(() => saves.length).toBe(2);
  expect(saves[1]).toMatchObject({ plantName: 'Unsaved plant', enableRelaySwitching: true, alternativePower: { enabled: false } });
  expect(saves[1]).toHaveProperty('sampleSeconds', 60);
  expect(saves[1]).toHaveProperty('csvMaxRows', 100000000);
  await expect(page.getByRole('status').filter({ hasText: 'Cockpit-Neustart ausstehend' })).toBeVisible();
  await page.getByRole('tab', { name: 'Leistungsdaten', exact: true }).click();
  await expect(page.getByRole('switch', { name: 'Alternative Leistungsdaten verwenden', exact: true })).toBeChecked();
  await page.getByRole('button', { name: 'Leistungsdaten speichern', exact: true }).click();
  await expect.poll(() => saves.length).toBe(3);
  expect(saves[2]).toMatchObject({ plantName: 'Unsaved plant', enableRelaySwitching: true, alternativePower: { enabled: true } });
  await page.getByRole('tab', { name: 'Anlage & Daten', exact: true }).click();
  await page.getByLabel('Aufbewahrung in Tagen', { exact: true }).fill('365');
  await expect(page.getByRole('button', { name: 'Einstellungen speichern', exact: true })).toBeDisabled();
  await page.getByRole('checkbox', { name: /Ich bestätige: Nach dem Neustart/ }).check();
  await expect(page.getByRole('button', { name: 'Einstellungen speichern', exact: true })).toBeEnabled();
  await page.getByRole('button', { name: 'Neu laden / Verwerfen', exact: true }).click();
  await expect(page.getByLabel('Aufbewahrung in Tagen', { exact: true })).toHaveValue('700');
  await page.locator('.settings-redesign').screenshot({ path: info.outputPath('settings-redesign.png') });
  for (const name of ['MQTT-Verbindung', 'Steuerung & Relais', 'Leistungsdaten', 'Benutzer & Zugriff']) {
    await page.getByRole('tab', { name, exact: true }).click();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  }
});

test('settings refresh keeps conflicts in an unrelated dirty section', async ({ page }) => {
  await mockAdminSettings(page);
  let values = { plantName: 'Original', retentionDays: 700, revision: 0 };
  let writes = 0;
  await page.route('**/api/v1/settings', route => {
    if (route.request().method() === 'POST') writes++;
    return route.fulfill({ json: { values, enabled: true, source: 'simulator', sampleSeconds: 5, activeRetentionDays: 700, restartRequired: false } });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByLabel('Anlagenname', { exact: true }).fill('Local draft');
  values = { plantName: 'Remote change', retentionDays: 700, revision: 1 };
  await page.getByRole('tab', { name: 'Leistungsdaten', exact: true }).click();
  await page.getByRole('button', { name: 'Verwerfen', exact: true }).click();
  await page.getByRole('tab', { name: 'Anlage & Daten', exact: true }).click();
  await expect(page.getByLabel('Anlagenname', { exact: true })).toHaveValue('Local draft');
  await page.getByRole('button', { name: 'Einstellungen speichern', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText('Einstellungen wurden inzwischen geändert');
  expect(writes).toBe(0);
  await page.getByRole('button', { name: 'Neu laden / Verwerfen', exact: true }).click();
  await expect(page.getByLabel('Anlagenname', { exact: true })).toHaveValue('Remote change');
});

test('settings sections expose pending retention confirmation before saving', async ({ page }) => {
  await mockAdminSettings(page);
  let values = { plantName: 'Test', retentionDays: 365, revision: 0, enableRelaySwitching: false,
    alternativePower: { enabled: false, heatpump: { topic: 'meter/power', payloadPath: '' }, heater: { topic: 'heater/power', payloadPath: '' } } };
  const saves: { retentionDays: number; confirmReduction: boolean }[] = [];
  await page.route('**/api/v1/settings', route => {
    if (route.request().method() === 'POST') {
      const body = route.request().postDataJSON(); saves.push(body);
      values = { ...body, revision: values.revision + 1 };
      return route.fulfill({ json: values });
    }
    return route.fulfill({ json: { values, enabled: true, source: 'simulator', sampleSeconds: 5, activeRetentionDays: 700, restartRequired: true } });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  for (const [tab, toggle, save] of [
    ['Steuerung & Relais', 'Relaisschaltung aktivieren', 'Relais-Einstellung speichern'],
    ['Leistungsdaten', 'Alternative Leistungsdaten verwenden', 'Leistungsdaten speichern']
  ]) {
    await page.getByRole('tab', { name: tab, exact: true }).click();
    await page.getByRole('switch', { name: toggle, exact: true }).check();
    await expect(page.getByRole('button', { name: save, exact: true })).toBeDisabled();
    await expect(page.getByRole('tabpanel', { name: tab, exact: true }).getByText('Gespeicherte Aufbewahrung: 365 Tage. Die Verkürzung gilt nach dem Neustart.', { exact: true })).toBeVisible();
    await page.getByRole('checkbox', { name: /Ich bestätige: Nach dem Neustart/ }).check();
    await page.getByRole('button', { name: save, exact: true }).click();
    await expect.poll(() => saves.length).toBe(tab === 'Leistungsdaten' ? 2 : 1);
    expect(saves.at(-1)).toMatchObject({ retentionDays: 365, confirmReduction: true });
  }
});

test('settings readers see disabled options without admin editors', async ({ page }) => {
  await mockAdminSettings(page);
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: { loginRequired: true, authenticated: true, username: 'viewer', role: 'reader', csrfToken: 'test' } }));
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await expect(page.getByLabel('Anlagenname', { exact: true })).toBeDisabled();
  await expect(page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true })).toHaveCount(0);
  await expect(page.getByRole('tab', { name: 'Benutzer & Zugriff', exact: true })).toHaveCount(0);
  await page.getByRole('tab', { name: 'Steuerung & Relais', exact: true }).click();
  await expect(page.getByRole('switch', { name: 'Relaisschaltung aktivieren', exact: true })).toBeDisabled();
  await expect(page.getByRole('radio')).toHaveCount(0);
  await page.getByRole('tab', { name: 'Leistungsdaten', exact: true }).click();
  await expect(page.getByRole('switch', { name: 'Alternative Leistungsdaten verwenden', exact: true })).toBeDisabled();
});

test('settings control mode keeps all explicit confirmations and updates MQTT lock', async ({ page }) => {
  await mockAdminSettings(page);
  let control = { enabled: false, active: false, profile: null as string | null, revision: 0, source: 'mqtt', brokerMatches: true, credentialsConfigured: true, externalMode: false };
  const writes: unknown[] = [];
  await page.route('**/api/v1/settings/control', route => {
    if (route.request().method() === 'POST') { const body = route.request().postDataJSON(); writes.push(body); control = { ...control, ...body, active: body.enabled, revision: control.revision + 1 }; }
    return route.fulfill({ json: control });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Steuerung & Relais', exact: true }).click();
  const form = page.locator('#settings-control form').first();
  await form.getByRole('radio').nth(1).check();
  await expect(form.getByRole('combobox')).toHaveCount(0);
  await expect(form.getByRole('status').filter({ hasText: 'Panasonic WH-SDC0509L3E5 / WH-WDG05LE5' })).toBeVisible();
  await form.getByRole('button', { name: 'Steuerungseinstellungen speichern', exact: true }).click();
  expect(writes).toHaveLength(0);
  for (const checkbox of await form.getByRole('checkbox').all()) await checkbox.check();
  await form.getByRole('button', { name: 'Steuerungseinstellungen speichern', exact: true }).click();
  await expect.poll(() => writes.length).toBe(1);
  expect(writes[0]).toMatchObject({ enabled: true, profile: 'aquarea-heishamon', confirmProfile: true, confirmSharedCredentials: true, confirmNoOtherWriters: true });
  await page.getByRole('tab', { name: 'MQTT-Verbindung', exact: true }).click();
  await expect(page.getByLabel('Broker-Adresse', { exact: true })).toBeDisabled();
});

test('settings account editor keeps role version and disabled semantics', async ({ page }) => {
  await mockAdminSettings(page);
  let account = { username: 'operator', role: 'writer', disabled: false, version: 3 };
  let saved: { role: string; disabled: boolean; password: string | null; expectedVersion: number } | undefined;
  await page.route('**/api/v1/users', route => route.fulfill({ json: [account] }));
  await page.route('**/api/v1/users/operator', route => {
    saved = route.request().postDataJSON();
    account = { ...account, role: saved!.role, disabled: saved!.disabled, version: 4 };
    return route.fulfill({ status: 204 });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Benutzer & Zugriff', exact: true }).click();
  const editor = page.locator('.settings-user');
  await editor.locator('summary').click();
  await expect(editor.getByRole('switch', { name: 'Konto aktiv', exact: true })).toBeChecked();
  await editor.getByRole('switch', { name: 'Konto aktiv', exact: true }).uncheck();
  await editor.getByRole('button', { name: 'Speichern operator', exact: true }).click();
  await expect.poll(() => saved).toBeTruthy();
  expect(saved).toEqual({ role: 'writer', disabled: true, password: null, expectedVersion: 3 });
});

for (const [label, model] of [
  ['known K-series', { rawIdentifier: 'E2 D5 0B 08 95 02 D6 0E 66 95', displayName: 'Panasonic WH-SDC0309K3E5 / WH-UDZ05KE5', known: true }],
  ['unknown', { rawIdentifier: 'FF FF FF FF FF FF FF FF FF FF', displayName: 'FF FF FF FF FF FF FF FF FF FF', known: false }],
  ['missing', { rawIdentifier: null, displayName: null, known: false }]
] as const) test(`device profile displays ${label} model without a dropdown`, async ({ page }, info) => {
  await mockAdminSettings(page);
  await page.route('**/api/v1/snapshot', async route => {
    const snapshot = await (await route.fetch()).json();
    await route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER, heatPumpModel: model } });
  });
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'Steuerung & Relais', exact: true }).click();
  const form = page.locator('#settings-control form').first();
  await expect(form.getByRole('combobox')).toHaveCount(0);
  await expect(form.getByLabel('Geräteprofil', { exact: true })).toHaveText(model.displayName ?? 'Warte auf das Wärmepumpenmodell.');
  await expect(form.getByRole('radio').first()).toBeChecked();
  await form.getByRole('radio').nth(1).check();
  await expect(form.getByRole('checkbox')).toHaveCount(2);
  for (const checkbox of await form.getByRole('checkbox').all()) await expect(checkbox).not.toBeChecked();
  await form.screenshot({ path: info.outputPath(`device-profile-${label}.png`) });
});

test('daily completeness hours default to twenty and update historical calendar classification', async ({ page }) => {
  await mockAdminSettings(page);
  let values = { plantName: 'Test', retentionDays: 700, revision: 0, enableRelaySwitching: false, dailyCompletenessHours: 20,
    alternativePower: { enabled: false, heatpump: null, heater: null } };
  await page.route('**/api/v1/settings', route => {
    if (route.request().method() === 'POST') {
      values = { ...route.request().postDataJSON(), revision: values.revision + 1 };
      return route.fulfill({ json: values });
    }
    return route.fulfill({ json: { values, enabled: true, source: 'simulator', sampleSeconds: 5, activeRetentionDays: 700, restartRequired: false } });
  });
  await page.route('**/api/v1/history/energy?*', route => route.fulfill({ json: {
    year: 2026, source: 'simulator', timeZone: 'Europe/Berlin', unit: 'kWh', dailyCompletenessHours: values.dailyCompletenessHours,
    days: [{ date: '2026-01-10', from: '2026-01-09T23:00:00Z', to: '2026-01-10T23:00:00Z', kwh: 19, validSeconds: 19 * 3600, expectedSeconds: 86400,
      status: 19 >= values.dailyCompletenessHours ? 'complete' : 'partial' }]
  } }));
  await page.goto('/');
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  const field = page.getByLabel('Tagesverlauf unvollständig ab', { exact: true });
  await expect(field).toHaveValue('20');
  await field.fill('18.5');
  await page.getByRole('button', { name: 'Einstellungen speichern', exact: true }).click();
  await expect.poll(() => values.dailyCompletenessHours).toBe(18.5);
  await page.reload();
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await expect(field).toHaveValue('18.5');
  await field.fill('22');
  await page.getByRole('button', { name: 'Neu laden / Verwerfen', exact: true }).click();
  await expect(field).toHaveValue('18.5');
  await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  const daily = page.getByRole('region', { name: 'Tagesverbrauch', exact: true });
  await expect(daily.getByText('Abgeschlossene Tage ab 18.5 h Abdeckung', { exact: false })).toBeVisible();
  await daily.getByText('Tagestabelle und Tagesauswahl', { exact: true }).click();
  await expect(daily.locator('tbody tr')).toContainText('Vollständig');
});

for (const rememberMe of [false, true]) test(`login remember checkbox is explicit and resets after logout: ${rememberMe}`, async ({ page }) => {
  let authenticated = false;
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: {
    loginRequired: true, authenticated, username: authenticated ? 'simulation' : undefined, role: 'reader', csrfToken: 'isolated-test-csrf'
  } }));
  await page.route('**/api/v1/auth/login', route => {
    expect(route.request().headers()['x-csrf-token']).toBe('isolated-test-csrf');
    expect(route.request().postDataJSON()).toEqual({ username: 'simulation', password: 'isolated-test-password', rememberMe });
    authenticated = true; return route.fulfill({ status: 204 });
  });
  await page.route('**/api/v1/auth/logout', route => { authenticated = false; return route.fulfill({ status: 204 }); });
  await page.goto('/');
  const checkbox = page.getByRole('checkbox', { name: 'Auf diesem Gerät 30 Tage angemeldet bleiben', exact: true });
  await expect(checkbox).not.toBeChecked();
  await expect(checkbox).toHaveAccessibleDescription(/sieben Tagen/);
  await page.getByLabel('Benutzername', { exact: true }).fill('simulation');
  await page.getByLabel('Passwort', { exact: true }).fill('isolated-test-password');
  if (rememberMe) await checkbox.check();
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click();
  await page.getByRole('button', { name: 'Abmelden', exact: true }).click();
  await expect(checkbox).not.toBeChecked();
  await expect(page.getByLabel('Passwort', { exact: true })).toHaveValue('');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});
