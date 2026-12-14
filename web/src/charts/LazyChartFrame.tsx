import { lazy, Suspense, type ComponentProps } from 'react';
import { t } from '../i18n/core';

function DownloadFailed() {
  return <div role="alert">
    {t('Daten konnten nicht geladen werden.')} <button type="button" onClick={() => window.location.reload()}>{t('Neu laden')}</button>
  </div>;
}

const Renderer = lazy<typeof import('./ChartFrame').ChartFrame>(() => import('./ChartFrame').then(
  module => ({ default: module.ChartFrame }),
  () => ({ default: DownloadFailed })
));

export function ChartFrame(props: ComponentProps<typeof Renderer>) {
  return <Suspense fallback={<div role="status" style={{ minHeight: props.height ?? 320 }}>
    {t('Diagramm wird geöffnet …')}
  </div>}>
    <Renderer {...props} />
  </Suspense>;
}
