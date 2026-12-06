import { Button } from './components/ui/button';
import { chartNumber, chartTime } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';

type Run = { from: number; to: number; kind: 'heating' | 'hotWater' | 'cooling' | 'defrost' | 'mixed' | 'unknown';
  heatingSeconds?: number; hotWaterSeconds?: number; coolingSeconds?: number; defrostSeconds?: number;
  counted?: boolean; uncertain?: boolean; defrostRelatedStart?: boolean; short?: boolean; critical?: boolean; observationGapSeconds?: number;
  unknownSeconds?: number; unknownDefrostSeconds?: number };
export type CycleDetails = {
  completeRuns: number; completeRunSeconds: number; recordedFinishedRuns?: number;
  shortestRunSeconds: number | null; longestRunSeconds: number | null; recentRuns: Run[];
  shortCycling: {
    minimumRunSeconds: number; eligibleRuns: number; shortRuns: number;
    coveredSeconds: number; expectedSeconds: number;
    hasIncompleteRuns: boolean;
    status: 'attention' | 'notAssessable' | 'partialData' | 'noShortRuns' | 'observedShortRuns'; reasonCode: string;
    excludedDefrostRuns?: number; evaluatedStarts?: number;
    gapToleranceSeconds?: number; criticalRunSeconds?: number; criticalRuns?: number;
    assessmentCriticalRuns?: number; maxStartsPerHour?: number; assessmentFrom?: number; assessmentTo?: number;
    ruleId: string; methodVersion: string;
  };
};
const runLabels = { heating: 'Heizlauf', hotWater: 'Warmwasserlauf', defrost: 'Abtaulauf',
  cooling: 'Kühllauf', mixed: 'Gemischter Lauf', unknown: 'Betriebsart unbekannt' } as const;
const statusLabels = { attention: 'Auffälliges Taktverhalten', notAssessable: 'Nicht beurteilbar',
  partialData: 'Nur eingeschränkt beurteilbar', noShortRuns: 'Keine kurzen Verdichterläufe beobachtet', observedShortRuns: 'Kurze Verdichterläufe beobachtet' } as const;


export function CycleFindings({ details, onOpenRun }: { details: CycleDetails; onOpenRun: (run: Run) => void }) {
  const finding = details.shortCycling;
  return <section className="diagnostics-finding" aria-label={t('Taktbewertung')} data-status={finding.status}>
    <h3>{t('Kurze Verdichterläufe')}</h3>
    <p className="diagnostics-finding-status"><span aria-hidden="true">{finding.status === 'attention' ? '⚠' : finding.status === 'noShortRuns' ? '✓' : 'ⓘ'}</span> <span>{t(statusLabels[finding.status])}</span></p>
    {finding.eligibleRuns > 0
      ? <p>{t('{0} von {1} bewertbaren abgeschlossenen Verdichterläufen waren kürzer als {2} Minuten.',
        [finding.shortRuns, finding.eligibleRuns, finding.minimumRunSeconds / 60])}</p>
      : <p>{t('Es gibt keine sicher bewertbaren abgeschlossenen Verdichterläufe ohne abtaubedingten Start.')}</p>}
    {finding.shortRuns > 0 && <p>{t('Vergleiche die kurzen Läufe im Messwertverlauf mit Außentemperatur, Vorlauf/Solltemperatur und Volumenstrom. Wiederkehrende kurze Läufe sind ein Anlass zur Prüfung, keine bestätigte Störung.')}</p>}
    {(finding.hasIncompleteRuns || finding.status === 'partialData' || finding.coveredSeconds < finding.expectedSeconds) &&
      <p>{t('Die Datenbasis ist unvollständig. Weitere kurze Läufe können außerhalb der vollständig beobachteten Läufe liegen.')}</p>}
    {(finding.excludedDefrostRuns ?? 0) > 0 && <p>{t('Abgeschlossene Läufe mit abtaubedingtem Start: {0}. Von der Kurztaktbewertung ausgenommen.', [finding.excludedDefrostRuns!])}</p>}
    <p>{t('Kritisch kurze Läufe unter 6 Minuten im Zeitraum: {0}.', [finding.criticalRuns ?? 0])}</p>
    <p className="settings-help">{t('Bewertbar sind abgeschlossene Läufe aller Betriebsarten mit erfasstem Start ohne lange Beobachtungslücke. Läufe mit abtaubedingtem Start sind ausgenommen. Entscheidend ist das Ende im gewählten Zeitraum.')}</p>
    <p>{t('Warnprüfung der letzten 24 Stunden ohne Abtaustarts: {0} kritisch kurze Läufe, maximal {1} Starts innerhalb einer Stunde.', [finding.assessmentCriticalRuns ?? 0, finding.maxStartsPerHour ?? 0])}</p>
    {finding.assessmentTo !== undefined && <p className="settings-help">{chartTime((finding.assessmentFrom ?? finding.assessmentTo - 86400) * 1000)} – {chartTime(finding.assessmentTo * 1000)}</p>}
    <p className="settings-help">{t('Warnschwellen: mehr als 3 Starts pro Stunde oder mindestens 3 kritisch kurze Läufe in 24 Stunden. Abtaubedingte Starts und ihre Läufe sind ausgeschlossen. Ein kurzer Lauf allein ist noch kein Warnbefund.')}</p>
    <dl className="diagnostics-run-stats">
      <div><dt>{t('Kürzester vollständiger Lauf')}</dt><dd>{duration(details.shortestRunSeconds)}</dd></div>
      <div><dt>{t('Mittlere vollständige Laufzeit')}</dt><dd>{duration(details.completeRuns > 0 ? details.completeRunSeconds / details.completeRuns : null)}</dd></div>
      <div><dt>{t('Längster vollständiger Lauf')}</dt><dd>{duration(details.longestRunSeconds)}</dd></div>
    </dl>
    <p className="settings-help">{t('Die Laufzeitstatistik umfasst alle vollständig beobachteten Verdichterläufe, einschließlich Warmwasser und gemischter Läufe.')}</p>
    <details>
      <summary>{t('Abgeschlossene Läufe im Detail')}</summary>
      <p className="settings-help">{t('Die Betriebsartenanteile einzelner Läufe zeigen die aufgezeichnete Datenbasis; die abgeleiteten Anteile stehen in den Laufzeitsummen darüber.')}</p>
      <p>{t('Angezeigt: {0} von {1} abgeschlossenen Läufen, neueste zuerst.', [details.recentRuns.length, details.recordedFinishedRuns ?? details.completeRuns])}</p>
      <ol className="diagnostics-events diagnostics-runs">
        {[...details.recentRuns].reverse().map(run => <li key={run.from}>
          <strong>{t(runLabels[run.kind])}</strong>
          <span>{chartTime(run.from * 1000)} – {chartTime(run.to * 1000)} · {run.uncertain ? t("Zeitraum einschließlich Systemausfall: {0}. Tatsächliche Laufzeit unbekannt.", [duration(run.to - run.from)]) : duration(run.to - run.from)}</span>
          {!run.uncertain && run.heatingSeconds !== undefined && <span>{t('Heizen {0} · Warmwasser {1} · Kühlen {2} · Abtauen {3} · Unbekannt {4}',
            [run.heatingSeconds, run.hotWaterSeconds ?? 0, run.coolingSeconds ?? 0, run.defrostSeconds ?? 0, run.unknownSeconds ?? 0].map(duration))}</span>}
          {!run.uncertain && (run.unknownSeconds ?? 0) > 0 && <span className="warning">{t('Nur {0} dieses Laufs sind nicht zugeordnet.', [duration(run.unknownSeconds!)])}</span>}
          {(run.unknownDefrostSeconds ?? 0) > 0 && <span>{t('Abtausignal fehlt für {0}.', [duration(run.unknownDefrostSeconds!)])}</span>}
          {run.counted !== false && !run.uncertain && !run.defrostRelatedStart && run.to - run.from < finding.minimumRunSeconds && <span className="warning">{t('Unter Mindestlaufzeit')}</span>}
          {run.defrostRelatedStart && <span>{t('Abtaubedingter Start – von der Kurztaktbewertung ausgeschlossen')}</span>}
          {run.uncertain && <span className="warning">{t('Unsicher: Beobachtungslücke über 5 Minuten')}</span>}
          {run.counted === false && <span>{t('Start nicht beobachtet: von der Bewertung ausgeschlossen')}</span>}
          {(run.observationGapSeconds ?? 0) > 0 && <span>{t('Beobachtungslücke im Lauf: {0}.', [duration(run.observationGapSeconds!)])}</span>}
          <Button onClick={() => onOpenRun(run)}>{t('Messwertverlauf öffnen')}</Button>
        </li>)}
      </ol>
    </details>
    <details>
      <summary>{t('Datenbasis & Methode')}</summary>
      <p>{t('Auswertbare Betriebsdaten: {0} von {1} ({2} %).',
        [duration(finding.coveredSeconds), duration(finding.expectedSeconds),
          chartNumber(finding.expectedSeconds > 0 ? finding.coveredSeconds * 100 / finding.expectedSeconds : 0)])}</p>
      <p>{t('Die Mindestlaufzeit ist eine Vergleichsschwelle, keine Herstellervorgabe. Voreinstellung: 10 Minuten. Die Auswahl ändert nur diese Auswertung, keine Geräteeinstellung.')}</p>
      <p>{t('Wärmewacht-Lückentoleranz: bis einschließlich 5 Minuten bleibt der letzte Zustand erhalten. Längere Lücken markieren den Lauf unsicher; er zählt nicht für kurze oder kritisch kurze Läufe. Die Lücken bleiben in der Zeitachse sichtbar.')}</p>
      <p>{t('Es gilt die historische Messqualität, ohne zusätzliche 120-Sekunden-Grenze. Unbekannte Abschnitte bleiben separat; bekannte Teile eines Laufs behalten ihre Betriebsart.')}</p>
      <p>{t('Regel: {0}, Methode {1}.', [finding.ruleId, finding.methodVersion])}</p>
    </details>
  </section>;
}
