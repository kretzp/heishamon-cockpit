import { diagnosticDuration as duration } from './diagnosticDuration';
import { t } from './i18n/core';
export function OutdoorSourceLimitNotice({ seconds }: { seconds: number }) {
  if (!(seconds>0)) return null;
  return <div className="outdoor-source-limit" role="alert"><strong>{t('Unvollständige Heizbilanz')}</strong>
    <p>{t('Wegen zu vieler Messkonfigurationen nicht ausgewertete Dauer: {0}.',[duration(seconds)])}</p>
    <p>{t('Die angezeigten Heizenergiesummen sind nur Teilmengen des Zeitraums. Die ausgeschlossene Dauer ist keine gemessene Verdichterlaufzeit. Bitte Zeitraum verkürzen.')}</p></div>;
}
