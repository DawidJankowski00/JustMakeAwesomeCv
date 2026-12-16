import { Link } from '@tanstack/react-router';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { useAuth } from '../../shared/auth';
import { buttonClass } from '../../shared/ui/styles';
import { useRecentCvs, useRecentOffers, useStages } from './api';

const mainButton =
  'flex w-full items-center justify-center rounded-lg bg-blue-700 px-5 py-4 text-lg font-semibold text-white hover:bg-blue-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-700';
const linkClass = 'font-medium text-blue-700 underline';

/** One "last changed" list with its loading, error and empty states. */
function Recent<T extends { id: string }>({
  title,
  empty,
  query,
  children,
}: {
  title: string;
  empty: string;
  query: {
    data: T[] | undefined;
    isPending: boolean;
    isError: boolean;
    error: unknown;
    refetch: () => unknown;
  };
  children: (item: T) => ReactNode;
}) {
  const { t } = useTranslation();
  const id = useId();

  return (
    <section
      aria-labelledby={id}
      className="min-w-0 rounded-xl border border-slate-200 bg-white p-5"
    >
      <h2 id={id} className="text-lg font-semibold">
        {title}
      </h2>
      {query.isPending && (
        <p aria-busy="true" className="mt-3 text-slate-600">
          {t('cvs.loading')}
        </p>
      )}
      {query.isError && (
        <div role="alert" className="mt-3 rounded-md bg-red-50 p-3 text-red-800">
          <p>{t(errorKey(query.error), { defaultValue: t('error.unknown') })}</p>
          <button
            type="button"
            className={`${buttonClass} mt-2`}
            onClick={() => {
              void query.refetch();
            }}
          >
            {t('cvs.retry')}
          </button>
        </div>
      )}
      {query.data?.length === 0 && <p className="mt-3 text-slate-600">{empty}</p>}
      {query.data && query.data.length > 0 && (
        <ul className="mt-2 divide-y divide-slate-200">
          {query.data.map((item) => (
            <li key={item.id} className="min-w-0 py-2.5 break-words">
              {children(item)}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

/** What the signed-in user changed last. Rendered only with an account, so a guest sends no requests. */
function RecentWork() {
  const { t, i18n } = useTranslation();
  const offers = useRecentOffers();
  const cvs = useRecentCvs();
  const stages = useStages();
  const dates = new Intl.DateTimeFormat(i18n.resolvedLanguage, { dateStyle: 'medium' });
  const changed = (at: string) => t('home.changed', { date: dates.format(new Date(at)) });

  return (
    <div className="mt-10 grid gap-6 md:grid-cols-2">
      <Recent title={t('home.recentOffers')} empty={t('home.noOffers')} query={offers}>
        {(offer) => {
          const stage = stages.data?.find((s) => s.id === offer.stage);
          const label = stage && (i18n.resolvedLanguage === 'pl' ? stage.labelPl : stage.labelEn);
          return (
            <>
              <Link to="/offers/$offerId" params={{ offerId: offer.id }} className={linkClass}>
                {offer.title}
              </Link>
              <p className="text-sm text-slate-600">
                {[offer.company, label, changed(offer.updatedAt)].filter(Boolean).join(' · ')}
              </p>
            </>
          );
        }}
      </Recent>
      <Recent title={t('home.recentCvs')} empty={t('home.noCvs')} query={cvs}>
        {(cv) => (
          <>
            <Link to="/editor/$cvId" params={{ cvId: cv.id }} className={linkClass}>
              {cv.name}
            </Link>
            <p className="text-sm text-slate-600">
              {[cv.language.toUpperCase(), changed(cv.updatedAt)].join(' · ')}
            </p>
          </>
        )}
      </Recent>
    </div>
  );
}

/** The start: the two main places of the app, and for a signed-in user what was changed last. */
export function LandingPage() {
  const { t } = useTranslation();
  const signedIn = useAuth((s) => s.status === 'signedIn');

  return (
    <main className="mx-auto w-full max-w-5xl px-4 py-10">
      <h1 className="text-3xl font-bold tracking-tight">{t('landing.title')}</h1>
      <p className="mt-2 text-lg text-slate-600">{t('landing.tagline')}</p>
      <div className="mt-8 grid gap-6 sm:grid-cols-2">
        <div>
          <Link to="/offers" className={mainButton}>
            {t('home.offers')}
          </Link>
          <p className="mt-2 text-sm text-slate-600">{t('home.offersHint')}</p>
        </div>
        <div>
          <Link to="/editor" className={mainButton}>
            {t('home.creator')}
          </Link>
          <p className="mt-2 text-sm text-slate-600">{t('home.creatorHint')}</p>
        </div>
      </div>
      <nav aria-label={t('home.more')} className="mt-6 flex flex-wrap gap-3">
        <Link to="/offers/new" className={buttonClass}>
          {t('home.addOffer')}
        </Link>
        <Link to="/cvs" className={buttonClass}>
          {t('nav.cvs')}
        </Link>
        <Link to="/profile" className={buttonClass}>
          {t('nav.profile')}
        </Link>
        <Link to="/stats" className={buttonClass}>
          {t('nav.stats')}
        </Link>
      </nav>
      {signedIn && <RecentWork />}
    </main>
  );
}
