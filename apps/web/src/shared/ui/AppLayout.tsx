import { Link, Outlet } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { isSupportedLanguage, supportedLanguages } from '../../i18n';
import { useAuth } from '../auth';
import { useSignInWhenSignedOut } from '../auth/useSignInWhenSignedOut';

const navLink =
  'rounded-md px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-blue-600';

/** Shell of the signed-in pages: navigation, language and account. */
export function AppLayout() {
  const { t, i18n } = useTranslation();
  const user = useAuth((s) => s.user);
  const signOut = useAuth((s) => s.signOut);
  useSignInWhenSignedOut();

  return (
    <div className="min-h-screen bg-slate-50 text-slate-900">
      <header className="border-b border-slate-200 bg-white">
        <div className="mx-auto flex max-w-6xl flex-wrap items-center gap-x-6 gap-y-2 px-4 py-3">
          <Link to="/" className="font-semibold">
            JustMakeAwsomeCv
          </Link>
          <nav aria-label={t('nav.main')} className="flex flex-1 flex-wrap gap-1">
            <Link
              to="/cvs"
              className={navLink}
              activeProps={{ 'aria-current': 'page', className: 'bg-slate-100' }}
            >
              {t('nav.cvs')}
            </Link>
            <Link
              to="/offers"
              className={navLink}
              activeOptions={{ exact: false }}
              activeProps={{ 'aria-current': 'page', className: 'bg-slate-100' }}
            >
              {t('nav.offers')}
            </Link>
            <Link
              to="/profile"
              className={navLink}
              activeProps={{ 'aria-current': 'page', className: 'bg-slate-100' }}
            >
              {t('nav.profile')}
            </Link>
            <Link
              to="/stats"
              className={navLink}
              activeProps={{ 'aria-current': 'page', className: 'bg-slate-100' }}
            >
              {t('nav.stats')}
            </Link>
            <Link
              to="/settings"
              className={navLink}
              activeProps={{ 'aria-current': 'page', className: 'bg-slate-100' }}
            >
              {t('nav.settings')}
            </Link>
          </nav>
          <select
            aria-label={t('landing.language')}
            className="rounded border border-slate-300 bg-white px-2 py-1 text-sm"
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
          {user && (
            <div className="flex items-center gap-3 text-sm">
              <span className="text-slate-600">{t('nav.signedInAs', { name: user.name })}</span>
              <button
                type="button"
                className="rounded-md border border-slate-300 px-3 py-1.5 hover:bg-slate-100"
                onClick={() => {
                  void signOut();
                }}
              >
                {t('nav.signOut')}
              </button>
            </div>
          )}
        </div>
      </header>
      <main className="mx-auto max-w-6xl px-4 py-8">
        <Outlet />
      </main>
    </div>
  );
}
