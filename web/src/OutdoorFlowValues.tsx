import { chartNumber } from './charts/chartFormat';
import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
import type { OutdoorFlowContext } from './outdoorTypes';
const number = (v: number | null | undefined) => v == null ? '—' : chartNumber(v);
const percent = (s: number, all: number) => all > 0 ? chartNumber(Math.floor(s * 1000 / all) / 10) + ' %' : '—';
const flowReasons: Record<string,string> = {
  flowUnavailable: 'Vorlaufdaten nicht verfügbar.', flowTooShort: 'Beobachtungsdauer für Vorlaufvergleich zu kurz.',
  flowCoverage: 'Gemeinsame Vorlaufabdeckung unter 80 %.', noActiveHeating: 'Kein belegter aktiver Heizbetrieb für Vorlaufkontext.',
  unknownActivity: 'Aktiver Heizbetrieb teilweise nicht belegbar.', flowGaps: 'Vorlaufkontext lückenhaft.',
};
export const isFlowReason = (reason: string): boolean => Object.hasOwn(flowReasons,reason);
export function flowReasonText(reason: string, flow?: OutdoorFlowContext | null): string {
  if (flow && reason==='unknownActivity') return t('Aktiver Heizbetrieb für {0} nicht belegbar. Die Vorlaufabdeckung bezieht sich nur auf den belegten Betrieb.',[duration(flow.unknownActivitySeconds)]);
  if (flow && reason==='flowTooShort') return t('Vorlaufvergleich erst ab 01:00:00 gemeinsamer Messzeit; vorhanden: {0}.',[duration(flow.pairedSeconds)]);
  if (flow && reason==='flowCoverage') return t('Gemeinsame Vorlaufdaten decken {0} des belegten aktiven Heizbetriebs ab; erforderlich sind mindestens 80 %.',[percent(flow.pairedSeconds,flow.activeSeconds)]);
  return t(flowReasons[reason]??'Vorlaufdaten nicht verfügbar.');
}
export function FlowValues({ flow }: { flow?: OutdoorFlowContext | null }) {
  if (!flow) return <p>{flowReasonText('flowUnavailable')}</p>;
  return <><dl className="diagnostics-metrics">
    <div><dt>{t('Aktiver Heizbetrieb für Vorlaufkontext')}</dt><dd>{duration(flow.activeSeconds)}</dd></div>
    <div><dt>{t('Vorlauf-Ist Ø')}</dt><dd>{number(flow.actualMeanC)} °C · {percent(flow.actualSeconds,flow.activeSeconds)}</dd></div>
    <div><dt>{t('Vorlauf-Soll Ø (Anlage)')}</dt><dd>{number(flow.targetMeanC)} °C · {percent(flow.targetSeconds,flow.activeSeconds)}</dd></div>
    <div><dt>{t('Gemeinsame Ist-/Sollzeiten')}</dt><dd>{duration(flow.pairedSeconds)} · {percent(flow.pairedSeconds,flow.activeSeconds)}</dd></div>
    <div><dt>{t('Vorlauf-Ist / Soll auf gemeinsamer Basis')}</dt><dd>{number(flow.pairedActualMeanC)} / {number(flow.pairedTargetMeanC)} °C</dd></div>
    <div><dt>{t('Ist − Soll auf gemeinsamer Basis')}</dt><dd>{number(flow.differenceK)} K</dd></div>
    <div><dt>{t('Davon mit abgeleiteter Betriebsart')}</dt><dd>{duration(flow.derivedSeconds)}</dd></div>
    {flow.unknownActivitySeconds > 0 && <div><dt>{t('Aktiver Heizbetrieb teilweise nicht belegbar.')}</dt><dd>{duration(flow.unknownActivitySeconds)}</dd></div>}
  </dl>{(flow.comparisonIssues??[]).map(reason=><p key={reason}>{flowReasonText(reason,flow)}</p>)}
    {flow.activeSeconds > 0 && (flow.actualMeanC === null || flow.targetMeanC === null) && <p>{t('Kein gültiger Vorlaufwert im belegten aktiven Heizbetrieb. Fehlende Werte werden nicht durch 0 °C ersetzt.')}</p>}</>;
}
