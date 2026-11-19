import { useTranslation } from 'react-i18next';
import { isSupportedLanguage, supportedLanguages } from './i18n';

const featureKeys = ['cv', 'offers', 'ai'] as const;

export function App() {
  const { t, i18n } = useTranslation();

  return (
    <div className="min-h-screen bg-slate-50 text-slate-900 dark:bg-slate-950 dark:text-slate-100">
      <header className="mx-auto flex max-w-4xl items-center justify-between px-6 py-6">
        <span className="font-semibold">{t('app.title')}</span>
        <label className="flex items-center gap-2 text-sm">
          {t('app.language')}
          <select
            className="rounded border border-slate-300 bg-transparent px-2 py-1 dark:border-slate-700"
            value={i18n.resolvedLanguage}
            onChange={(event) => {
              if (isSupportedLanguage(event.target.value)) {
                void i18n.changeLanguage(event.target.value);
              }
            }}
          >
            {supportedLanguages.map((language) => (
              <option key={language} value={language}>
                {language.toUpperCase()}
              </option>
            ))}
          </select>
        </label>
      </header>

      <main className="mx-auto max-w-4xl px-6 py-16">
        <h1 className="text-4xl font-bold tracking-tight">{t('app.title')}</h1>
        <p className="mt-4 text-lg text-slate-600 dark:text-slate-300">{t('app.tagline')}</p>
        <ul className="mt-10 grid gap-4 sm:grid-cols-3">
          {featureKeys.map((key) => (
            <li key={key} className="rounded-lg border border-slate-200 p-4 dark:border-slate-800">
              {t(`app.features.${key}`)}
            </li>
          ))}
        </ul>
        <p role="status" className="mt-10 text-sm text-slate-500">
          {t('app.status')}
        </p>
      </main>
    </div>
  );
}
