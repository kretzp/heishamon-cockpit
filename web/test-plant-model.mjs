import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { derivePlantState, readNumber, readConfiguration } from './src/plant/plantModelState.ts';
import { resolve, models, layout } from './src/plant/plantHousing.ts';
import React from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { transformSync } from 'rolldown/experimental';

function componentModule(name, imports = {}) {
  let source = readFileSync(new URL(`./src/plant/${name}.tsx`, import.meta.url), 'utf8');
  for (const [path, url] of Object.entries({
    react: import.meta.resolve('react'),
    '../i18n/core': new URL('./src/i18n/core.ts', import.meta.url).href,
    './plantHousing': new URL('./src/plant/plantHousing.ts', import.meta.url).href,
    ...imports
  })) source = source.replace(`'${path}'`, JSON.stringify(url));
  const js = transformSync(`${name}.tsx`, source, { jsx: { runtime: 'classic' } }).code;
  const module = `import React from ${JSON.stringify(import.meta.resolve('react'))};\n${js}`;
  return `data:text/javascript;base64,${Buffer.from(module).toString('base64')}`;
}
const { PlantDiagram } = await import(componentModule('PlantDiagram', {
  './PlantHousingSvg': componentModule('PlantHousingSvg')
}));

const now = Date.now();
const value = (key, number, quality = 'valid') => ({ key, value: number, quality, unit: '', receivedAtUtc: new Date(now).toISOString(), retained: false });
const sample = (changes = {}) => ({ brokerConnected: true, deviceAvailability: 'online', values: Object.entries({ heatpumpState: 1, compressorFrequency: 34, waterFlow: 20, pumpSpeed: 2000, fanSpeed: 420, defrostState: 0, threeWayValveState: 0, operatingMode: 4, ...changes }).map(([key, n]) => value(key, n)) });

test('heater status requires live binary data and is independent of compressor activity', () => {
  for (const n of [0, 1]) assert.equal(derivePlantState(sample({ internalHeaterState: n, heatpumpState: 0, compressorFrequency: 0 }), true).heaterState, n);
  assert.equal(derivePlantState(sample(), true).heaterState, null);
  for (const n of [null, -1, 2, '1', NaN]) assert.equal(derivePlantState(sample({ internalHeaterState: n }), true).heaterState, null);
  const base = sample({ internalHeaterState: 1 });
  for (const patch of [{ quality: 'stale' }, { quality: 'invalid' }, { retained: true }, { receivedAtUtc: null }]) {
    const snapshot = { ...base, values: base.values.map(v => v.key === 'internalHeaterState' ? { ...v, ...patch } : v) };
    assert.equal(derivePlantState(snapshot, true).heaterState, null);
  }
  assert.equal(derivePlantState(base, false).heaterState, null);
  assert.equal(derivePlantState({ ...base, brokerConnected: false }, true).heaterState, null);
  assert.equal(derivePlantState({ ...base, deviceAvailability: 'offline' }, true).heaterState, null);
});

test('heater symbol follows every catalog housing and shows warmth only when on', () => {
  for (const model of models) {
    const profile = resolve(model.signature);
    const geometry = layout(profile);
    const owner = geometry.indoor ?? geometry.outdoor;
    for (const state of [0, 1, null]) {
      const markup = renderToStaticMarkup(React.createElement(PlantDiagram, {
        profile, config: readConfiguration(null),
        plant: derivePlantState(sample({ internalHeaterState: state }), true), reading: () => '—'
      }));
      if (state === null) { assert.ok(!markup.includes('class="plant-heater')); continue; }
      assert.ok(markup.includes(`class="plant-heater${state === 1 ? ' is-on' : ''}"`));
      assert.ok(markup.includes(`translate(${owner.x + owner.width / 2 - 24} ${owner.y - 52})`));
      assert.equal(markup.includes('class="plant-heater-warmth"'), state === 1);
      assert.ok(markup.includes(`aria-label="Hydraulik &amp; Energiefluss · Heizstab: ${state === 1 ? 'Ein' : 'Aus'}"`));
      assert.ok(markup.includes(`aria-label="Heizstab: ${state === 1 ? 'Ein' : 'Aus'}"`));
      assert.ok(owner.y - 52 > 70, 'symbol must clear the model heading');
    }
  }
});

test('actual activity uses valve, defrost and compressor rather than selected mode alone', () => {
  assert.equal(derivePlantState(sample(), true).activity, 'heating');
  assert.equal(derivePlantState(sample({ threeWayValveState: 1 }), true).activity, 'dhw');
  assert.equal(derivePlantState(sample({ defrostState: 1 }), true).activity, 'defrost');
  assert.equal(derivePlantState(sample({ operatingMode: 1 }), true).activity, 'cooling');
  const idle = derivePlantState(sample({ compressorFrequency: 0, waterFlow: 0, pumpSpeed: 0, fanSpeed: 0 }), true);
  assert.equal(idle.activity, 'idle');
  const trailing = derivePlantState(sample({ compressorFrequency: 0 }), true);
  assert.equal(trailing.pumpRunning, true);
  assert.equal(trailing.fanRunning, true);
  assert.equal(trailing.refrigerantRunning, false);
});
test('missing, retained and disconnected inputs never animate as live data', () => {
  for (const sampleValue of [value('x', null), value('x', '34'), value('x', NaN), value('x', 34, 'stale'), { ...value('x', 34), retained: true }]) assert.equal(readNumber([sampleValue], 'x', true), null);
  assert.equal(readNumber([value('x', 0)], 'x', true), 0);
  for (const snapshot of [null, { ...sample(), brokerConnected: false }, { ...sample(), deviceAvailability: 'offline' }]) {
    const state = derivePlantState(snapshot, true);
    assert.equal(state.pumpRunning, false); assert.equal(state.fanRunning, false);
  }
  assert.equal(derivePlantState(sample(), false).activity, 'unknown');
  const state = derivePlantState({ ...sample(), values: sample().values.map(v => v.key === 'pumpSpeed' ? { ...v, quality: 'stale' } : v) }, true);
  assert.equal(state.pumpRunning, false);
});
test('configuration is validated and never grants device control', () => {
  assert.deepEqual(readConfiguration('{broken'), readConfiguration(null));
  assert.equal(readConfiguration('{"zones":6,"zone1":"invalid","speed":99}').zones, 1);
  assert.equal(readConfiguration('{"zones":2,"zone1":"radiator","speed":1.5}').zone1, 'radiator');
});
test('visual profiles stay in sync with every backend model and preserve proportions', () => {
  const source = readFileSync('../src/Cockpit.Domain/HeatPumpModels.cs', 'utf8');
  const entries = [...source.matchAll(/new\((\d+|null), "([^"]+)", "([^"]+)"\)/g)];
  assert.equal(models.length, entries.length);
  for (const [, id, signature, name] of entries) {
    assert.equal(resolve(signature).name, name);
    if (id !== 'null') assert.equal(resolve(id).name, name);
    const geometry = layout(resolve(signature));
    if (geometry.indoor) assert.ok(Math.abs(geometry.indoor.width / geometry.indoor.mmWidth - geometry.scale) < 1e-9);
  }
  assert.equal(resolve('unknown').known, false);
});

test('circulation follows pump speed independently of flow', () => {
  for (const waterFlow of [0, 20, null]) {
    const state = derivePlantState(sample({ compressorFrequency: 0, pumpSpeed: 2000, waterFlow }), true);
    assert.equal(state.activity, 'circulate');
    assert.equal(state.pumpRunning, true);
  }
  const stopped = derivePlantState(sample({ compressorFrequency: 0, pumpSpeed: 0, waterFlow: 20 }), true);
  assert.equal(stopped.activity, 'idle');
  assert.equal(stopped.pumpRunning, false);
});
test('unusable pump speed never falls back to flow or asserts standby', () => {
  const base = sample({ compressorFrequency: 0 });
  const withoutPump = base.values.filter(v => v.key !== 'pumpSpeed');
  for (const pump of [null, value('pumpSpeed', null), value('pumpSpeed', -1), value('pumpSpeed', '2000'), value('pumpSpeed', NaN), value('pumpSpeed', Infinity), value('pumpSpeed', 2000, 'stale'), value('pumpSpeed', 2000, 'invalid'), { ...value('pumpSpeed', 2000), retained: true }, { ...value('pumpSpeed', 2000), receivedAtUtc: null }]) {
    const state = derivePlantState({ ...base, values: [...withoutPump, ...(pump ? [pump] : [])] }, true);
    assert.equal(state.activity, 'unknown');
    assert.equal(state.pumpRunning, false);
  }
});

test('off uses validated heat pump state and preserves pump run-on', () => {
  const off = derivePlantState(sample({ heatpumpState: 0, compressorFrequency: 0 }), true);
  assert.equal(off.activity, 'off');
  assert.equal(off.pumpRunning, true);
  assert.equal(off.refrigerantRunning, false);
  assert.equal(derivePlantState(sample({ heatpumpState: 0, pumpSpeed: 0 }), true).pumpRunning, false);
  assert.equal(derivePlantState(sample({ heatpumpState: 0, defrostState: 1 }), true).activity, 'defrost');
  assert.equal(derivePlantState(sample({ heatpumpState: 0 }), false).activity, 'unknown');
  for (const quality of ['stale', 'invalid', 'unknown']) {
    const snapshot = sample({ heatpumpState: 0 });
    assert.equal(derivePlantState({ ...snapshot, values: snapshot.values.map(v => v.key === 'heatpumpState' ? { ...v, quality } : v) }, true).activity, 'unknown');
  }
});
