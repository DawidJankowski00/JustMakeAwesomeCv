import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { isSupportedLanguage, supportedLanguages } from '../../i18n';

const featureKeys = ['cv', 'offers', 'ai'] as const;

export function LandingPage() {
  const { t, i18n } = useTranslation();

  return (
    <div className="min-h-screen bg-slate-50 text-slate-900">
      <header className="mx-auto flex max-w-4xl items-center justify-between px-6 py-6">
        <span className="font-semibold">{t('landing.title')}</span>
        <label className="flex items-center gap-2 text-sm">
          {t('landing.language')}
          <select
            className="rounded border border-slate-300 bg-white px-2 py-1"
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
        <h1 className="text-4xl font-bold tracking-tight">{t('landing.title')}</h1>
        <p className="mt-4 text-lg text-slate-600">{t('landing.tagline')}</p>
        <Link
          to="/editor"
          className="mt-8 inline-flex rounded-lg bg-blue-600 px-5 py-3 font-semibold text-white hover:bg-blue-700 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-600"
        >
          {t('landing.cta')}
        </Link>
        <ul className="mt-10 grid gap-4 sm:grid-cols-3">
          {featureKeys.map((key) => (
            <li key={key} className="rounded-lg border border-slate-200 bg-white p-4">
              {t(`landing.features.${key}`)}
            </li>
          ))}
        </ul>
        <p role="status" className="mt-10 text-sm text-slate-500">
          {t('landing.status')}
        </p>
      </main>
    </div>
  );
}
