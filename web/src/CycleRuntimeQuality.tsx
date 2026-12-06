import { t } from './i18n/core';

type RuntimeData = {
  runSeconds: number; heatingSeconds: number; hotWaterSeconds: number; coolingSeconds?: number;
  defrostRunSeconds: number; otherRunSeconds: number;
  measuredRuntimeSeconds?: number; derivedRuntimeSeconds?: number; systemOutageSeconds?: number;
  derivedHeatingSeconds?: number; derivedHotWaterSeconds?: number; derivedCoolingSeconds?: number;
  derivedDefrostSeconds?: number; derivedOtherSeconds?: number;
};

export function CycleRuntimeQuality({ data, formatDuration }: {
  data: RuntimeData; formatDuration: (seconds: number | null) => string;
}) {
  const rows = [
    ['Heizen', data.heatingSeconds, data.derivedHeatingSeconds ?? 0],
    ['Warmwasser', data.hotWaterSeconds, data.derivedHotWaterSeconds ?? 0],
    ['Kühlen', data.coolingSeconds ?? 0, data.derivedCoolingSeconds ?? 0],
    ['Abtauen', data.defrostRunSeconds, data.derivedDefrostSeconds ?? 0],
    ['Nicht zugeordnet', data.otherRunSeconds, data.derivedOtherSeconds ?? 0],
  ] as const;
  return <section className="diagnostics-runtime-quality" aria-label={t('Datenbasis der Laufzeiten')}>
    <h3>{t('Datenbasis der Laufzeiten')}</h3>
    <dl className="diagnostics-metrics">
      <div><dt>{t('Gemessen')}</dt><dd>{formatDuration(data.measuredRuntimeSeconds ?? null)}</dd></div>
      <div><dt>{t('Abgeleitet')}</dt><dd>{formatDuration(data.derivedRuntimeSeconds ?? null)}</dd></div>
      <div><dt>{t('Ausgeschlossen – Systemausfall')}</dt><dd>{formatDuration(data.systemOutageSeconds ?? 0)}</dd></div>
    </dl>
    <p className="settings-help">{t('Gemessen und abgeleitet ergeben zusammen die Verdichterlaufzeit. Ausfallzeit ist nicht enthalten. Sobald Verdichterzustand oder Betriebsart abgeleitet sind, zählt die Zeit einmal zu abgeleitet.')}</p>
    <div className="diagnostics-table-scroll" role="region" aria-label={t('Laufzeiten nach Betriebsart')}>
      <table className="diagnostics-runtime-table" role="table">
        <caption>{t('Gemessene und abgeleitete Laufzeiten je Betriebsart')}</caption>
        <thead role="rowgroup"><tr role="row"><th scope="col" role="columnheader">{t('Betriebsart')}</th><th scope="col" role="columnheader">{t('Gemessen')}</th><th scope="col" role="columnheader">{t('Abgeleitet')}</th><th scope="col" role="columnheader">{t('Gesamt')}</th></tr></thead>
        <tbody role="rowgroup">{rows.map(([label, total, derived]) => <tr key={label} role="row">
          <th scope="row" role="rowheader">{t(label)}</th>
          {([['Gemessen', total - derived], ['Abgeleitet', derived], ['Gesamt', total]] as const).map(([kind, seconds]) =>
            <td key={kind} role="cell"><span className="diagnostics-mobile-label" aria-hidden="true">{t(kind)}</span>
              <span className="diagnostics-runtime-value">{formatDuration(seconds)}</span></td>)}
        </tr>)}</tbody>
      </table>
    </div>
  </section>;
}
