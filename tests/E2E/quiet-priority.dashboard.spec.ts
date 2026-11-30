import { test, expect, openOverview } from './coverage-fixture';

test('quiet priority opens charts from model and overview and follows quiet mode in history', async ({ page }, info) => {
  await page.goto('/');
  const model = page.locator('.plant-operating-status');
  await expect(model).toContainText('Flüsterpriorität');
  await expect(model).toContainText('Geräusch');
  await model.getByRole('button', { name: 'Flüsterpriorität – Diagramm öffnen' }).click();
  await expect(page.getByRole('dialog')).toContainText('Flüsterpriorität');
  await page.getByRole('button', { name: 'Diagramm schließen', exact: true }).click();
  await openOverview(page);
  const tile = page.getByRole('article', { name: 'Flüsterpriorität', exact: true });
  await expect(tile).toContainText('Geräusch');
  const tiles = page.locator('.plant-details > article');
  await expect(tiles).toHaveCount(7);
  expect(await tiles.evaluateAll(nodes => nodes.map(n => n.classList.contains('quietModePriority') ? 'priority' : n.classList.contains('quietMode') ? 'quiet' : n.classList.contains('heatingRegulation') ? 'regulation' : 'other').slice(3, 6))).toEqual(['quiet', 'priority', 'regulation']);
  if (info.project.name === 'desktop') {
    const tops = await tiles.evaluateAll(nodes => nodes.map(n => Math.round(n.getBoundingClientRect().top)));
    expect(new Set(tops).size).toBe(1);
  }
  await page.locator('.plant-details').screenshot({ path: info.outputPath('quiet-priority-overview.png') });
  await tile.click();
  await expect(page.getByRole('dialog')).toContainText('Flüsterpriorität');
  await page.getByRole('button', { name: 'Diagramm schließen', exact: true }).click();
  await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  const headings = page.locator('[data-history-kind="state"] h2');
  await expect(headings.filter({ hasText: 'Flüsterpriorität' })).toBeVisible();
  expect((await headings.allTextContents()).slice(2, 5)).toEqual(['Flüstermodus', 'Flüsterpriorität', 'Heizungsregelung']);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('missing priority stays unknown and existing layouts gain it after quiet mode', async ({ page, request }) => {
  await page.addInitScript(() => localStorage.setItem('heishamon-cockpit.overview-order.v1', JSON.stringify({details:['activeError','quietMode','heatpumpState','heatingRegulation','internalHeaterState','heatingControlMode']})));
  const snapshot = await (await request.get('/api/v1/snapshot')).json();
  snapshot.values = snapshot.values.map((v: { key: string }) => v.key === 'quietModePriority' ? { ...v, value: null, quality: 'unknown' } : v);
  await page.route('**/api/v1/snapshot', route => route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER } }));
  await page.goto('/');
  await expect(page.locator('.plant-operating-status')).toContainText('Unbekannt');
  await openOverview(page);
  await expect(page.getByRole('article', { name: 'Flüsterpriorität', exact: true })).toContainText('Unbekannt');
  expect(await page.locator('.plant-details > article').evaluateAll(nodes => nodes.map(n => n.getAttribute('data-sort-key')).slice(0, 4))).toEqual(['activeError','quietMode','quietModePriority','heatpumpState']);
});
