import { test } from 'node:test';
import assert from 'node:assert/strict';
import { plantCheckVerdict } from './src/plantCheckVerdict.ts';
import { setLanguage } from './src/i18n/core.ts';
function fixture(ruleId) {
  const finding = { ruleId, status: 'partial', coveredSeconds: 3540, expectedSeconds: 3600 };
  const data = { cycling: { eligibleRuns: 2, shortRuns: 0, hasIncompleteRuns: true, excludedDefrostRuns: 0, evaluatedStarts: 2 },
    runtime: { systemOutageSeconds: 510, derivedRuntimeSeconds: 60 },
    energy: { exclusions: [{ reason: 'invalidPower', seconds: 60 }], combined: { unmeasuredAuxiliarySeconds: 0, derivedModeSeconds: 30 } },
    heater: { activeSeconds: 0, unknownSeconds: 60 } };
  return { finding, data };
}
test('today-like partial judgments remain scoped and keep concrete limitations', () => {
  setLanguage('de');
  for (const [id, tone, expectedTitle, reason] of [
    ['compressor-short-runs', 'positive', 'Keine kurzen Läufe', 'nicht vollständig beobachtete'],
    ['recorded-runtime-coverage', 'negative', 'Systemausfall von 00:08:30', '00:01:00 abgeleitete'],
    ['recorded-energy-coverage', 'positive', 'Bilanz für erfasste Energiepaare', '00:01:00 nicht bilanziert'],
    ['recorded-heater-use', 'positive', 'Kein aktives Heizstabsignal', '00:01:00 unbekannt'],
  ]) {
    const { finding, data } = fixture(id); const v = plantCheckVerdict(finding, data);
    assert.equal(v.tone, tone); assert.ok(v.title.startsWith(expectedTitle));
    assert.ok(v.limitation.startsWith('eingeschränkt beurteilbar: ')); assert.ok(v.limitation.includes(reason));
  }
});
test('no data never produces positive judgment', () => {
  for (const id of ['compressor-short-runs','recorded-runtime-coverage','recorded-energy-coverage','recorded-heater-use']) {
    const { finding, data } = fixture(id); finding.coveredSeconds = 0;
    const v = plantCheckVerdict(finding, data);
    assert.equal(v.tone, 'neutral'); assert.ok(v.limitation.startsWith('nicht beurteilbar: '));
  }
});
test('defrost-only runs are neutral, observed short runs neutral and proven warning negative', () => {
  const { finding, data } = fixture('compressor-short-runs');
  data.cycling.eligibleRuns=0; data.cycling.excludedDefrostRuns=8; data.cycling.evaluatedStarts=0;
  let v=plantCheckVerdict(finding,data);assert.equal(v.tone,'neutral');assert.ok(v.limitation.includes('alle beobachteten Starts abtaubedingt'));
  data.cycling.eligibleRuns=2; data.cycling.shortRuns=1;
  assert.equal(plantCheckVerdict(finding,data).tone,'neutral');
  finding.status='attention';assert.equal(plantCheckVerdict(finding,data).tone,'negative');
});
test('active heater and cooling-only balance remain observations without fault judgments', () => {
  const h=fixture('recorded-heater-use');h.data.heater.activeSeconds=30;
  assert.equal(plantCheckVerdict(h.finding,h.data).tone,'neutral');
  const e=fixture('recorded-energy-coverage');e.finding.coveredSeconds=0;e.data.energy.exclusions=[{reason:'cooling',seconds:3600}];
  const v=plantCheckVerdict(e.finding,e.data);assert.equal(v.tone,'neutral');assert.ok(v.limitation.includes('Kühlbetrieb'));
});
test('recorded sustained operation is positive without completed regular runs and still exposes gaps', () => {
  const {finding,data}=fixture('compressor-short-runs');
  data.cycling.eligibleRuns=0;data.cycling.excludedDefrostRuns=8;data.cycling.evaluatedStarts=0;
  data.operation={sustainedOperation:true,longestRunningSeconds:1800,unknownSeconds:60,minimumSeconds:600,regularStops:0};
  finding.reasonCode='observedContinuousOperation';
  const v=plantCheckVerdict(finding,data);
  assert.equal(v.tone,'positive');assert.equal(v.title,'Keine kurzen Takte im beobachteten Betrieb');
  assert.ok(v.limitation.includes('Messabdeckung'));assert.ok(v.limitation.includes('00:01:00 ohne sichere Verdichter- oder Abtauzustände'));
  assert.ok(v.limitation.includes('Abtauunterbrechungen ausgenommen'));
  finding.status='attention';assert.equal(plantCheckVerdict(finding,data).tone,'negative');
  finding.status='partial';finding.coveredSeconds=0;assert.equal(plantCheckVerdict(finding,data).tone,'neutral');
  finding.coveredSeconds=3540;data.operation.sustainedOperation=false;assert.equal(plantCheckVerdict(finding,data).tone,'neutral');
});
test('complete evidence needs no limitation and unknown heater energy remains explicit', () => {
  const h=fixture('recorded-heater-use');h.finding.coveredSeconds=3600;h.data.heater.unknownSeconds=0;
  assert.equal(plantCheckVerdict(h.finding,h.data).limitation,'');
  const e=fixture('recorded-energy-coverage');e.data.energy.combined.unmeasuredAuxiliarySeconds=120;
  assert.ok(plantCheckVerdict(e.finding,e.data).limitation.includes('00:02:00 Heizstabenergie unbekannt'));
});
test('headlines and limitations translate into all application languages', () => {
  for (const lang of ['en','fr','es','it','pt']) {
    setLanguage(lang);
    for (const id of ['compressor-short-runs','recorded-runtime-coverage','recorded-energy-coverage','recorded-heater-use']) {
      const {finding,data}=fixture(id);const v=plantCheckVerdict(finding,data);
      assert.ok(v.title);assert.ok(v.limitation);assert.ok(!v.limitation.includes('eingeschränkt beurteilbar'));
    }
  }
  setLanguage('de');
});
