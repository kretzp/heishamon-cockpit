export type OutdoorEnergy = { complete: boolean; thermalKwh: number | null; electricalKwh: number | null; auxiliaryKwh: number | null;
  standbyKwh: number | null; defrostKwh: number | null; seconds: number; derivedSeconds: number; defrostSeconds: number;
  intervals: number; performanceFactor: number | null };
export type OutdoorSource = { id: string; electricalSource: string; generation: string; from: number; to: number };
export type OutdoorSourceDay = { sourceId: string; observedHeatingSeconds: number; classed: OutdoorEnergy; unclassified: OutdoorEnergy; incomplete: OutdoorEnergy };
export type OutdoorDay = { date: string; from: number; to: number; meanTemperatureC: number | null; temperatureSeconds: number;
  temperatureIntervals: number; qualifiedWeather: boolean; observedHeatingSeconds: number; unknownStateSeconds: number;
  systemOutageSeconds: number; sources: OutdoorSourceDay[]; exclusions: { reason: string; seconds: number }[] };
export type OutdoorBin = { sourceId: string; lowerC: number; upperC: number; heatingDays: number; smallSample: boolean;
  observedHeatingSeconds: number; energy: OutdoorEnergy; dates: string[] };
export type OutdoorResult = { from: number; to: number; expectedSeconds: number; temperatureSeconds: number; observedHeatingSeconds: number;
  unknownStateSeconds: number; systemOutageSeconds: number; standbyKwh: number | null; classed: OutdoorEnergy; unclassified: OutdoorEnergy;
  incomplete: OutdoorEnergy; sources: OutdoorSource[]; bins: OutdoorBin[]; days: OutdoorDay[]; methodVersion: string; timeZone: string };
export function shiftDay(day: string, delta: number): string {
  const date = new Date(day + 'T00:00:00Z'); date.setUTCDate(date.getUTCDate() + delta); return date.toISOString().slice(0, 10);
}
export function berlinToday(): string {
  const parts = new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/Berlin', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date());
  const part = (key: string) => parts.find(p => p.type === key)!.value;
  return `${part('year')}-${part('month')}-${part('day')}`;
}
