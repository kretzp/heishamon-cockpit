import { t } from './i18n/core';
import { useLanguage } from './i18n/Language';

export function WaermewachtCredits() {
  useLanguage();
  return <section className="panel diagnostics-panel">
    <h3>{t('Danksagung an Wärmewacht')}</h3>
    <p>{t('Danke an @n42net und alle Mitwirkenden von Wärmewacht. Das Original für Home Assistant hat diese Diagnose inspiriert.')}</p>
    <div className="diagnostics-links">
      <a href="https://github.com/waermewacht/integration" target="_blank" rel="noopener noreferrer">{t('Wärmewacht auf GitHub')}</a>
      <a href="https://waermewacht.github.io/integration/?lang=de" target="_blank" rel="noopener noreferrer">{t('Wärmewacht ausprobieren')}</a>
    </div>
  </section>;
}
