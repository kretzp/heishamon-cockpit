export type HeaterSignal = { coveredSeconds: number; activeSeconds: number; unknownSeconds: number; expectedSeconds: number };
export type HeaterVerdictInput = { status: string; provenKwh: number; defrostKwh: number; signal?: HeaterSignal | null };
// Signal evidence is independent of the qualified weather/charge energy cohort.
// A warning or any proven activation retains priority over the extra off finding.
export function heaterCheckVerdict(value: HeaterVerdictInput) {
  const noUse = value.status !== 'attention' && value.signal != null && value.signal.coveredSeconds > 0
    && value.signal.activeSeconds === 0 && value.provenKwh === 0 && value.defrostKwh === 0;
  return { noUse, tone: value.status === 'attention' ? 'negative' : noUse || value.status === 'normal' ? 'positive' : 'neutral' } as const;
}
