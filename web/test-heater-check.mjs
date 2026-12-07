import { test } from 'node:test';
import assert from 'node:assert/strict';
import { heaterCheckVerdict } from './src/heaterCheckVerdict.ts';
const off = { status: 'notAssessable', provenKwh: 0, defrostKwh: 0,
  signal: { coveredSeconds: 30, activeSeconds: 0, unknownSeconds: 3600, expectedSeconds: 3630 } };
test('known-off portions are positive independently of missing energy or source changes', () => {
  assert.deepEqual(heaterCheckVerdict(off), { noUse: true, tone: 'positive' });
});
test('no data and any recorded heater activation do not prove no use', () => {
  for (const signal of [null, { ...off.signal, coveredSeconds: 0 }, { ...off.signal, activeSeconds: 30 }]) {
    assert.deepEqual(heaterCheckVerdict({ ...off, signal }), { noUse: false, tone: 'neutral' });
  }
});
test('warnings and proven heater energy retain priority', () => {
  assert.deepEqual(heaterCheckVerdict({ ...off, status: 'attention' }), { noUse: false, tone: 'negative' });
  assert.equal(heaterCheckVerdict({ ...off, provenKwh: 0.1 }).noUse, false);
  assert.equal(heaterCheckVerdict({ ...off, defrostKwh: 0.1 }).noUse, false);
});
test('existing energy judgments work without optional signal evidence', () => {
  assert.deepEqual(heaterCheckVerdict({ status: 'normal', provenKwh: 0.1, defrostKwh: 0 }), { noUse: false, tone: 'positive' });
});
