/** Elapsed time, not a time of day: hours never wrap at 24. */
export function diagnosticDuration(seconds: number | null | undefined): string {
  if (seconds == null || !Number.isFinite(seconds) || seconds < 0) return '—';
  const whole = Math.round(seconds);
  const hours = Math.floor(whole / 3600);
  const minutes = Math.floor(whole % 3600 / 60);
  const remainder = whole % 60;
  return [hours, minutes, remainder].map(value => String(value).padStart(2, '0')).join(':');
}
