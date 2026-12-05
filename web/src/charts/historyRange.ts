export type TimeRange = { from: number; to: number };
export type SamplingPeriod = { from: number; sampleSeconds: number };
export function samplingGrid(range: TimeRange, fallback: number, periods: SamplingPeriod[] = []): number {
  const gcd = (a: number, b: number): number => b === 0 ? a : gcd(b, a % b);
  return periods.reduce((grid, period, i) => period.from * 1000 < range.to
    && (i + 1 === periods.length || periods[i + 1].from * 1000 > range.from)
    ? grid === 0 ? period.sampleSeconds : grid / gcd(grid, period.sampleSeconds) * period.sampleSeconds : grid, 0) || fallback;
}
export const MAX_RANGE = 700 * 86400000;
export function zoomRange(range: TimeRange, factor: number, domain: TimeRange, minimum = 60000): TimeRange {
  const width = Math.min(domain.to - domain.from, Math.max(minimum, (range.to - range.from) * factor));
  const from = Math.max(domain.from, Math.min(domain.to - width, (range.from + range.to - width) / 2));
  return { from: Math.round(from), to: Math.round(from + width) };
}
export function boundedRange(from: number, to: number): TimeRange | null {
  return Number.isFinite(from) && Number.isFinite(to) && from >= 0 && to > from && to - from <= MAX_RANGE ? { from, to } : null;
}
export function csvAllowed(range: TimeRange, keys: number, sampleSeconds: number, periods: SamplingPeriod[] = [], maxRows = 100000) {
  const rows = periods.length ? periods.reduce((sum, period, i) => {
    const from = Math.max(range.from, period.from * 1000);
    const to = Math.min(range.to, i + 1 < periods.length ? periods[i + 1].from * 1000 : range.to);
    const step = period.sampleSeconds * 1000;
    return sum + (to > from ? Math.ceil(to / step) - Math.ceil(from / step) : 0);
  }, 0) : Math.ceil((range.to - range.from) / (sampleSeconds * 1000));
  return range.to - range.from <= 30 * 86400000 && rows * keys <= maxRows;
}
