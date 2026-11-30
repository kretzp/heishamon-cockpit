import { useEffect, useState, type ReactNode } from 'react';
import { t, text as localizeText } from '../i18n/core';
import { Button } from '../components/ui/button';
import { defaults, parseOptions, type Preferences } from './metricChartOptions';
import './metric-chart.css';

interface ChartSettingsProps {
  preferences: Preferences;
  save: (next: Preferences) => void;
  states?: boolean;
  showColor?: boolean;
  resetColor?: string;
  heights?: number[];
  defaultHeight?: number;
  notice?: string;
  children?: ReactNode;
}
export function ChartSettings({ preferences, save, states = false, showColor = true,
  resetColor = defaults.color, heights = [300, 420, 600], defaultHeight = 420, notice = '', children }: ChartSettingsProps) {
  const [draft, setDraft] = useState(preferences.advanced);
  const [error, setError] = useState('');
  useEffect(() => setDraft(preferences.advanced), [preferences.advanced]);
  return <>
      <details className="chart-settings"><summary>{t("Diagramm anpassen")}</summary><div className="toolbar">
        <label>{t("Darstellung")}<select disabled={states} value={preferences.type} onChange={e => save({
              ...preferences,
              type: e.target.value as Preferences['type']
            })}><option value="line">{t("Linie")}</option><option value="bar">{t("Balken")}</option><option value="scatter">{t("Punkte")}</option></select></label>
        {showColor && <label>{t("Farbe")}<input disabled={states} type="color" value={preferences.color} onChange={e => save({
              ...preferences,
              color: e.target.value
            })} /></label>}
        <label><input type="checkbox" disabled={states} checked={preferences.area} onChange={e => save({
              ...preferences,
              area: e.target.checked
            })} />{t("Fläche")}</label>
        <label><input type="checkbox" disabled={states} checked={preferences.step} onChange={e => save({
              ...preferences,
              step: e.target.checked
            })} />{t("Stufenlinie")}</label>
        <label><input type="checkbox" disabled={states} checked={preferences.symbols} onChange={e => save({
              ...preferences,
              symbols: e.target.checked
            })} />{t("Messpunkte")}</label>
        <label className="chart-height-control">{t("Höhe")}<select value={preferences.height} onChange={e => save({
              ...preferences,
              height: Number(e.target.value)
            })}>{localizeText(heights.map(n => <option key={n} value={n}>{localizeText(n)}{t(" px")}</option>))}</select></label>
        <label>{t("Renderer")}<select value={preferences.renderer} onChange={e => save({
              ...preferences,
              renderer: e.target.value as Preferences['renderer']
            })}><option value="svg">{t("SVG")}</option><option value="canvas">{t("Canvas")}</option></select></label>
      </div><label className="chart-options-label">{t("Erweiterte ECharts-Optionen (JSON)")}<textarea spellCheck={false} value={draft} onChange={e => setDraft(e.target.value)} /></label>
      <p>{t("Alle ECharts-Kernmodule sind geladen. JSON-Optionen werden über die Grundeinstellungen gelegt; Komponentenlisten werden positionsweise ergänzt. Beispiel: ")}<code>{'{"series":[{"markLine":{"data":[{"yAxis":40}]}}]}'}</code>{t(". Daten können mit eigenen Optionen überschrieben werden. JavaScript-Callbacks, externe Erweiterungen (z. B. ECharts GL) und zusätzliche Kartendaten sind hier nicht enthalten. ")}<a href="https://echarts.apache.org/en/option.html" target="_blank" rel="noreferrer">{t("ECharts-Optionsreferenz")}</a></p>
      <Button onClick={() => {
          try {
            parseOptions(draft);
            save({
              ...preferences,
              advanced: draft
            });
            setError('');
          } catch {
            setError('Ungültige Optionen: Ein gültiges JSON-Objekt mit höchstens 100.000 Zeichen wird erwartet.');
          }
        }}>{t("Optionen anwenden")}</Button>{localizeText(' ')}
      <Button onClick={() => {
          const next = {
            ...defaults,
            height: defaultHeight,
            color: resetColor
          };
          setDraft('{}');
          save(next);
          setError('');
        }}>{t("Einstellungen zurücksetzen")}</Button>
      {children}{notice && <p role="status">{localizeText(notice)}</p>}</details>
{preferences.advanced.trim() !== '{}' && <p className="warning">{t("Benutzerdefinierte ECharts-Optionen aktiv. Maßgeblich bleiben die Originalwerte in Tabelle und CSV.")}</p>}
{error && <p className="warning" role="alert">{localizeText(error)}</p>}
</>;
}
