import { SourcePages, useSourcePage } from './SourcePages';
import { t } from './i18n/core';
import type { EfficiencyProvenance } from './outdoorTypes';
import { chartTime } from './charts/chartFormat';
export const powerProfileName = (value: EfficiencyProvenance) => value.profile.method === 'operator-confirmed-v1'
  ? t('Bestätigte gemeinsame Messkonfiguration') : t('Historischer Shelly-Messpfad · C/A');
export function SourceProvenance({ value }: { value?: EfficiencyProvenance | null }) {
  return value ? <VerifiedProvenance value={value} /> : null;
}
function VerifiedProvenance({ value }: { value: EfficiencyProvenance }) {
  const pages = useSourcePage(value.sessions);
  return <>
    <p>{powerProfileName(value)} · {t('{0} belegte Messsitzungen', [value.sessions.length])}</p>
    <p className="settings-help">{value.profile.method === 'operator-confirmed-v1'
      ? t('Derselbe Stromzähler und dieselbe Kanalzuordnung wurden für diese Messsitzungen bestätigt. Die ursprünglichen Kennungen bleiben erhalten.')
      : t('Herkunft anhand originaler Shelly-Frames, Kennungen und Kanalzuordnung geprüft. Heutige Messkonfigurationen bleiben getrennt.')}</p>
    <details className="diagnostics-technical"><summary>{t('Herkunft und Messsitzungen')}</summary>
      <p>{value.profile.method} · {value.profile.channels} · {value.profile.id}</p>
      <SourcePages sessions page={pages.page} total={value.sessions.length} onChange={pages.setPage} />
      {pages.visible.map(s => <p key={s.generation}>{s.generation} · {chartTime(s.from * 1000)} – {chartTime(s.to * 1000)}</p>)}
    </details>
  </>;
}
