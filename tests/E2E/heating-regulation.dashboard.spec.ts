import { test, expect, openOverview } from './coverage-fixture';

test('heating regulation is visible in the model, overview, controls and its own history chart', async ({ page, request }, info) => {
  const snapshot = await (await request.get('/api/v1/snapshot')).json();
  await page.route('**/api/v1/snapshot', route => route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER } }));
  await page.goto('/');
  await expect(page.locator('.plant-operating-status')).toContainText('Heizungsregelung');
  await expect(page.locator('.plant-operating-status')).toContainText('Effizienz');
  await expect(page.locator('.plant-operating-status')).toContainText('Flüstermodus');
  await page.locator('.plant-canvas').screenshot({ path: info.outputPath('heating-regulation-model.png') });
  await page.locator('.plant-operating-status').getByRole('button', { name: 'Heizungsregelung – Diagramm öffnen' }).click();
  await expect(page.getByRole('dialog')).toContainText('Heizungsregelung');
  await page.getByRole('button', { name: 'Diagramm schließen', exact: true }).click();
  await openOverview(page);
  const card = page.getByRole('article', { name: 'Heizungsregelung', exact: true });
  await expect(card).toContainText('Effizienz');
  await page.getByRole('button', { name: 'Steuerung', exact: true }).click();
  await expect(page.getByRole('article', { name: 'Heizungsregelung', exact: true })).toContainText('Effizienz');
  await page.getByRole('button', { name: 'Verlauf', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Heizungsregelung', exact: true, level: 2 })).toBeVisible();
  await page.screenshot({ path: info.outputPath('heating-regulation-history.png') });
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBeTruthy();
});

test('model regulation status translates and marks stale readings', async ({ page, request }) => {
  const snapshot = await (await request.get('/api/v1/snapshot')).json();
  snapshot.values = snapshot.values.map((v: { key: string }) => ['heatingRegulation', 'quietMode'].includes(v.key) ? { ...v, quality: 'stale', retained: true } : v);
  await page.route('**/api/v1/snapshot', route => route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER } }));
  await page.goto('/');
  const status = page.locator('.plant-operating-status');
  await expect(status).toContainText('Effizienz · Veraltet');
  for (const [language, efficiency] of [['en','Efficiency'], ['fr','Efficacité'],
    ['es','Eficiencia'], ['it','Efficienza'], ['pt','Eficiência']]) {
    await page.getByTestId('language-picker').selectOption(language);
    await expect(status).toContainText(efficiency);
    await expect(status).not.toContainText('Veraltet');
  }
});

test('unknown regulation remains unknown rather than becoming comfort', async ({ page, request }) => {
  const snapshot = await (await request.get('/api/v1/snapshot')).json();
  snapshot.values = snapshot.values.map((v: { key: string }) => v.key === 'heatingRegulation' ? { ...v, value: null, quality: 'unknown' } : v);
  await page.route('**/api/v1/snapshot', route => route.fulfill({ json: { ...snapshot, revision: Number.MAX_SAFE_INTEGER } }));
  await page.goto('/');
  await expect(page.locator('.plant-operating-status')).toContainText('Unbekannt');
  await expect(page.locator('.plant-operating-status')).not.toContainText('Komfort');
  await openOverview(page);
  await expect(page.getByRole('article', { name: 'Heizungsregelung', exact: true })).toContainText('Unbekannt');
});
