import assert from 'node:assert/strict';
import { test } from 'node:test';
import { diagnosticDuration } from './src/diagnosticDuration.ts';

test('diagnostic durations use exact clock fields without a 24-hour wrap', () => {
  for (const [seconds, expected] of [[0,'00:00:00'],[30,'00:00:30'],[60,'00:01:00'],
    [2310,'00:38:30'],[3600,'01:00:00'],[18930,'05:15:30'],[48480,'13:28:00'],
    [90061,'25:01:01'],[604800,'168:00:00']]) assert.equal(diagnosticDuration(seconds), expected);
});
test('averaged durations round to a whole second including carries', () => {
  assert.equal(diagnosticDuration(59.6), '00:01:00');
  assert.equal(diagnosticDuration(3599.8), '01:00:00');
});
test('missing or invalid durations remain unknown', () => {
  for (const value of [null,undefined,NaN,Infinity,-1]) assert.equal(diagnosticDuration(value), '—');
});
