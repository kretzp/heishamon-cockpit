export type EfficiencyProvenance = { profile: { id: string; method: string; channels: string }; sessions: { generation: string; from: number; to: number }[] };
export type OutdoorEnergy = { complete: boolean; thermalKwh: number | null; electricalKwh: number | null; auxiliaryKwh: number | null;
  standbyKwh: number | null; defrostKwh: number | null; seconds: number; derivedSeconds: number; defrostSeconds: number;
  intervals: number; performanceFactor: number | null };
export type OutdoorSource = { id: string; electricalSource: string; generation: string; from: number; to: number; provenance?: EfficiencyProvenance | null };
export type OutdoorSourceDay = { sourceId: string; observedHeatingSeconds: number; classed: OutdoorEnergy; unclassified: OutdoorEnergy; incomplete: OutdoorEnergy; flow?: OutdoorFlowContext | null };
export type OutdoorDay = { date: string; from: number; to: number; meanTemperatureC: number | null; temperatureSeconds: number;
  temperatureIntervals: number; qualifiedWeather: boolean; observedHeatingSeconds: number; unknownStateSeconds: number;
  systemOutageSeconds: number; sources: OutdoorSourceDay[]; unassignedIncomplete?: OutdoorEnergy | null; exclusions: { reason: string; seconds: number }[] };
export type OutdoorBin = { sourceId: string; lowerC: number; upperC: number; heatingDays: number; smallSample: boolean;
  observedHeatingSeconds: number; energy: OutdoorEnergy; dates: string[]; flow?: OutdoorFlowContext | null };
export type OutdoorFlowContext = { activeSeconds: number; unknownActivitySeconds: number; actualSeconds: number; targetSeconds: number;
  pairedSeconds: number; derivedSeconds: number; actualMeanC: number | null; targetMeanC: number | null;
  pairedActualMeanC: number | null; pairedTargetMeanC: number | null; differenceK: number | null; comparisonReady: boolean; comparisonIssues: string[] };
export type OutdoorComparisonObservation = { bin: OutdoorBin; meanWeatherC: number | null; minimumWeatherC: number | null;
  maximumWeatherC: number | null; reasons: string[] };
export type OutdoorComparisonSource = { id: string; electricalSource: string; generation: string; aId: string | null; bId: string | null };
export type OutdoorComparisonClass = { lowerC: number; upperC: number; a: OutdoorComparisonObservation[]; b: OutdoorComparisonObservation[] };
export type OutdoorStandardizationClass = { lowerC: number; upperC: number; aReasons: string[]; bReasons: string[]; referenceWeight: number | null; eligible: boolean };
export type OutdoorStandardizationSide = { measured: OutdoorEnergy; common: OutdoorEnergy; excluded: OutdoorEnergy;
  unclassified: OutdoorEnergy; incomplete: OutdoorEnergy; observedHeatingSeconds: number; heatCoverage: number | null;
  electricalCoverage: number | null; standardizedPerformanceFactor: number | null; referenceElectricalKwh: number | null };
export type OutdoorStandardization = { sourceId: string; a: OutdoorStandardizationSide; b: OutdoorStandardizationSide;
  classes: OutdoorStandardizationClass[]; reasons: string[]; limitations: string[]; ready: boolean; referenceThermalKwh: number;
  referenceElectricalChangePercent: number | null; methodVersion: string };
export type OutdoorComparisonResult = { a: OutdoorResult; b: OutdoorResult; sources: OutdoorComparisonSource[];
  classes: OutdoorComparisonClass[]; overlapDays: number; differentLengths: boolean; methodVersion: string; standardizations: OutdoorStandardization[] };
export type OutdoorResult = { from: number; to: number; expectedSeconds: number; temperatureSeconds: number; observedHeatingSeconds: number;
  unknownStateSeconds: number; systemOutageSeconds: number; standbyKwh: number | null; classed: OutdoorEnergy; unclassified: OutdoorEnergy;
  incomplete: OutdoorEnergy; sources: OutdoorSource[]; bins: OutdoorBin[]; days: OutdoorDay[]; methodVersion: string; timeZone: string; sourceLimitSeconds: number; analysisComplete?: boolean };
export function shiftDay(day: string, delta: number): string {
  const date = new Date(day + 'T00:00:00Z'); date.setUTCDate(date.getUTCDate() + delta); return date.toISOString().slice(0, 10);
}
export function berlinToday(): string {
  const parts = new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/Berlin', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date());
  const part = (key: string) => parts.find(p => p.type === key)!.value;
  return `${part('year')}-${part('month')}-${part('day')}`;
}
