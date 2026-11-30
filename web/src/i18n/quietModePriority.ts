import { getLanguage, t } from './core.ts';

// Capacity is a priority setting here; the generic Leistung label means power.
export function quietModePriorityLabel(value: number): string | null {
  if (value === 0) return t('Geräusch');
  if (value === 1) return getLanguage() === 'de' ? 'Leistung' : t('Kapazität');
  return null;
}
