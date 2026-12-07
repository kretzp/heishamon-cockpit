import { t } from './i18n/core.ts';
import { chartNumber } from './charts/chartFormat.ts';
import { diagnosticDuration as duration } from './diagnosticDuration.ts';
import type { Finding, Result } from './PlantCheck';

export type Verdict = { tone: 'positive' | 'negative' | 'neutral'; title: string; limitation: string };
export function plantCheckVerdict(finding: Finding, result: Result): Verdict {
  const reasons: string[] = [];
  const covered = finding.coveredSeconds > 0;
  const missing = Math.max(0, finding.expectedSeconds - finding.coveredSeconds);
  const coverage = () => t('{0} % Messabdeckung', [chartNumber(Math.floor(finding.coveredSeconds * 1000 / finding.expectedSeconds) / 10)]);
  const finish = (tone: Verdict['tone'], title: string, assessable = covered): Verdict => ({ tone, title,
    limitation: reasons.length ? t(assessable ? 'eingeschränkt beurteilbar: {0}' : 'nicht beurteilbar: {0}', [reasons.join('; ')]) : '' });
  switch (finding.ruleId) {
    case 'compressor-short-runs': {
      const cycling = result.cycling;
      if (missing > 0) reasons.push(coverage());
      if (cycling.hasIncompleteRuns) reasons.push(t('nicht vollständig beobachtete Verdichterläufe'));
      if (finding.status === 'attention') return finish('negative', t('Auffälliges Taktverhalten erkannt'), true);
      if (covered && cycling.shortRuns === 0 && result.operation?.sustainedOperation && finding.reasonCode === 'observedContinuousOperation') {
        if (result.operation.unknownSeconds > 0) reasons.push(t('{0} ohne sichere Verdichter- oder Abtauzustände', [duration(result.operation.unknownSeconds)]));
        reasons.push(t('Abtauunterbrechungen ausgenommen'));
        return finish('positive', t('Keine kurzen Takte im beobachteten Betrieb'));
      }
      if (!covered || cycling.eligibleRuns === 0) {
        reasons.push(t(covered && (cycling.excludedDefrostRuns ?? 0) > 0 && (cycling.evaluatedStarts ?? 0) === 0
          ? 'alle beobachteten Starts abtaubedingt' : 'keine vollständig bewertbaren regulären Läufe'));
        return finish('neutral', t('Keine regulären Läufe bewertbar'), false);
      }
      return finish(cycling.shortRuns > 0 ? 'neutral' : 'positive', t(cycling.shortRuns > 0
        ? 'Kurze Verdichterläufe beobachtet' : 'Keine kurzen Läufe in den bewertbaren Verdichterläufen'));
    }
    case 'recorded-runtime-coverage':
      if (missing > 0) reasons.push(coverage());
      if (result.runtime.derivedRuntimeSeconds > 0) reasons.push(t('{0} abgeleitete Laufzeit', [duration(result.runtime.derivedRuntimeSeconds)]));
      if (!covered) { reasons.push(t('keine auswertbaren Betriebszustände')); return finish('neutral', t('Betriebsdaten nicht beurteilbar')); }
      if (result.runtime.systemOutageSeconds > 0) return finish('negative', t('Systemausfall von {0} erkannt', [duration(result.runtime.systemOutageSeconds)]));
      return finish('positive', t('Betriebsdaten für die erfassten Abschnitte verfügbar'));
    case 'recorded-energy-coverage':
      if (!covered) {
        reasons.push(t(result.energy.exclusions.length > 0 && result.energy.exclusions.every(e => e.reason === 'cooling')
          ? 'aktiver Kühlbetrieb liegt außerhalb der Heiz- und Warmwasserbilanz' : 'keine gültigen Energiepaare'));
        return finish('neutral', t('Keine Heiz- oder Warmwasserbilanz beurteilbar'));
      }
      if (missing > 0) reasons.push(t('{0} nicht bilanziert', [duration(missing)]));
      if (result.energy.combined.derivedModeSeconds > 0) reasons.push(t('{0} mit abgeleiteter Betriebsart', [duration(result.energy.combined.derivedModeSeconds)]));
      if (result.energy.combined.unmeasuredAuxiliarySeconds > 0) reasons.push(t('{0} Heizstabenergie unbekannt', [duration(result.energy.combined.unmeasuredAuxiliarySeconds)]));
      return finish('positive', t('Bilanz für erfasste Energiepaare nachvollziehbar'));
    case 'recorded-heater-use':
      if (result.heater.unknownSeconds > 0) reasons.push(t('Heizstabsignal während {0} unbekannt', [duration(result.heater.unknownSeconds)]));
      if (!covered) { if (!reasons.length) reasons.push(t('keine gültigen Heizstabsignale')); return finish('neutral', t('Heizstabeinsatz nicht beurteilbar')); }
      return finish(result.heater.activeSeconds > 0 ? 'neutral' : 'positive', t(result.heater.activeSeconds > 0
        ? 'Aktives Heizstabsignal beobachtet' : 'Kein aktives Heizstabsignal beobachtet'));
    default:
      return finish('neutral', t('Nicht beurteilbar'), false);
  }
}
