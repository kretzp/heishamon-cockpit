import { test, expect, openOverview } from './coverage-fixture';

test('admin MCP switches persist through reload and risk warning follows all six languages', async ({ page }) => {
  // UI fixture only. The configured backend stays an isolated, control-disabled simulator.
  let config = { enabled: false, allowWrites: false, revision: 0 };
  const writes: string[] = [];
  await page.route('**/api/v1/auth/session', route => route.fulfill({ json: { loginRequired: false, authenticated: true, role: 'admin', username: 'fixture-admin', csrfToken: 'fixture-csrf' } }));
  await page.route('**/api/v1/users', route => route.fulfill({ json: [] }));
  await page.route('**/api/v1/settings/mcp/clients', route => route.fulfill({ json: [] }));
  await page.route('**/api/v1/settings/mcp', async route => {
    if (route.request().method() === 'POST') {
      expect(route.request().headers()['x-csrf-token']).toBe('fixture-csrf');
      config = { ...route.request().postDataJSON(), revision: config.revision + 1 };
    }
    await route.fulfill({ json: config });
  });
  page.on('request', request => { if (request.method() === 'POST' && /\/commands/.test(request.url())) writes.push(request.url()); });
  await page.goto('/'); await openOverview(page);
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'MCP', exact: true }).click();
  const panel = page.locator('#settings-mcp');
  const server = panel.getByRole('switch', { name: 'MCP-Server aktivieren', exact: true });
  const write = panel.getByRole('switch', { name: 'MCP-Schreibzugriff erlauben', exact: true });
  await expect(server).not.toBeChecked(); await expect(write).not.toBeChecked(); await expect(write).toBeDisabled();
  await server.check(); await write.check();
  await panel.getByRole('button', { name: 'Einstellungen speichern', exact: true }).click();
  await expect(panel.getByRole('status')).toContainText('MCP-Einstellungen gespeichert');
  await page.reload(); await openOverview(page);
  await page.getByRole('navigation').getByRole('button', { name: 'Einstellungen', exact: true }).click();
  await page.getByRole('tab', { name: 'MCP', exact: true }).click();
  await expect(panel.getByRole('switch').nth(0)).toBeChecked();
  await expect(panel.getByRole('switch').nth(1)).toBeChecked();
  for (const [language, warning] of [['de', 'auf eigenes Risiko'], ['en', 'at your own risk'], ['fr', 'à vos propres risques'], ['es', 'bajo su propio riesgo'], ['it', 'a proprio rischio'], ['pt', 'por sua conta e risco']]) {
    await page.getByTestId('language-picker').selectOption(language);
    await expect(panel.getByRole('note')).toContainText(warning);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
  }
  expect(writes).toEqual([]);
});
