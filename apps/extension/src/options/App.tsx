import { useId, useState } from 'react';
import type { Language } from '../shared/i18n';
import { saveSettings, type Settings } from '../shared/settings';
import { useDocumentLanguage, useTranslation } from '../ui/hooks';

/** Language and the defaults of the save form; saved as soon as they change. */
export function App() {
  const { t, language, settings, loaded } = useTranslation();
  useDocumentLanguage(language);
  const [saved, setSaved] = useState(false);
  const id = useId();

  const update = (patch: Partial<Settings>) => {
    setSaved(false);
    void saveSettings(patch).then(() => {
      setSaved(true);
    });
  };

  if (!loaded) {
    return null;
  }

  return (
    <main className="mx-auto max-w-xl space-y-4 p-6">
      <h1 className="text-xl font-semibold">{t('options.title')}</h1>
      <div>
        <label htmlFor={`${id}-language`} className="field-label">
          {t('options.language')}
        </label>
        <select
          id={`${id}-language`}
          className="field-input"
          value={settings.language}
          onChange={(event) => {
            update({ language: event.target.value as Language });
          }}
        >
          <option value="en">English</option>
          <option value="pl">Polski</option>
        </select>
      </div>
      <div>
        <label htmlFor={`${id}-stage`} className="field-label">
          {t('options.defaultStage')}
        </label>
        <select
          id={`${id}-stage`}
          className="field-input"
          value={settings.defaultStage}
          onChange={(event) => {
            update({ defaultStage: event.target.value as Settings['defaultStage'] });
          }}
        >
          <option value="Saved">{t('stage.Saved')}</option>
          <option value="Applied">{t('stage.Applied')}</option>
        </select>
      </div>
      <div>
        <label htmlFor={`${id}-cv`} className="field-label">
          {t('options.cvLanguage')}
        </label>
        <select
          id={`${id}-cv`}
          className="field-input"
          value={settings.cvLanguage ?? ''}
          onChange={(event) => {
            const value = event.target.value;
            update({ cvLanguage: value === 'pl' || value === 'en' ? value : null });
          }}
        >
          <option value="">{t('cvLanguage.none')}</option>
          <option value="pl">{t('cvLanguage.pl')}</option>
          <option value="en">{t('cvLanguage.en')}</option>
        </select>
      </div>
      <p role="status" className="min-h-5 text-sm text-emerald-800">
        {saved ? t('options.saved') : ''}
      </p>
      <p className="text-xs text-slate-600">{t('options.privacy')}</p>
    </main>
  );
}
