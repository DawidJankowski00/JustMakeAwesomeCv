import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

const featureKeys = ['cv', 'offers', 'ai'] as const;

export function LandingPage() {
  const { t } = useTranslation();

  return (
    <main className="mx-auto w-full max-w-4xl px-6 py-16">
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
  );
}
