import { useState } from 'react';
import { Button } from './components/ui/button';
import { t } from './i18n/core';
export const sourcePageSize = 64;
export function useSourcePage<T>(items: T[]) {
  const [selection, setSelection] = useState({ items, page: 0 });
  const page = selection.items === items ? Math.min(selection.page, Math.max(0, Math.ceil(items.length / sourcePageSize) - 1)) : 0;
  return { page, offset: page * sourcePageSize, visible: items.slice(page * sourcePageSize, (page + 1) * sourcePageSize),
    setPage: (value: number) => setSelection({ items, page: value }) };
}
export function SourcePages({ page, total, onChange, sessions = false }: { page: number; total: number; onChange: (page: number) => void; sessions?: boolean }) {
  if (total <= sourcePageSize) return null;
  return <div className="diagnostics-links" role="group" aria-label={t(sessions ? 'Messsitzungen blättern' : 'Messkonfigurationen blättern')}>
    <Button disabled={page === 0} onClick={() => onChange(page - 1)}>{t('Vorherige Seite')}</Button>
    <span>{t(sessions ? 'Messsitzungen {0}–{1} von {2}' : 'Messkonfigurationen {0}–{1} von {2}', [page * sourcePageSize + 1, Math.min(total, (page + 1) * sourcePageSize), total])}</span>
    <Button disabled={(page + 1) * sourcePageSize >= total} onClick={() => onChange(page + 1)}>{t('Nächste Seite')}</Button>
  </div>;
}
