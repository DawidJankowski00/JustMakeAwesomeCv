import { Link, useRouterState } from '@tanstack/react-router';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { isSupportedLanguage, supportedLanguages } from '../../i18n';
import { useAuth } from '../auth';

/** Outlines of the menu icons on a 24 × 24 grid. */
const icons = {
  home: 'M4 11 12 4l8 7v8a1 1 0 0 1-1 1h-4v-6H9v6H5a1 1 0 0 1-1-1z',
  creator: 'M4 20h4L19 9l-4-4L4 16zM13 7l4 4',
  cvs: 'M7 3h7l4 4v14H7zM14 3v4h4M10 12h5M10 16h5',
  offers: 'M4 8h16v11H4zM9 8V5h6v3M4 13h16',
  profile: 'M12 4l2.4 5 5.6.8-4 3.9.9 5.5-4.9-2.6-4.9 2.6.9-5.5-4-3.9 5.6-.8z',
  stats: 'M5 20V11M12 20V4M19 20v-6',
  settings:
    'M4 7h9M17 7h3M4 17h3M11 17h9M13 7a2 2 0 1 0 4 0 2 2 0 1 0-4 0M7 17a2 2 0 1 0 4 0 2 2 0 1 0-4 0',
} as const;

const entries = [
  { to: '/', icon: 'home', label: 'nav.home' },
  { to: '/editor', icon: 'creator', label: 'nav.creator' },
  { to: '/cvs', icon: 'cvs', label: 'nav.cvs' },
  { to: '/offers', icon: 'offers', label: 'nav.offers' },
  { to: '/profile', icon: 'profile', label: 'nav.profile' },
  { to: '/stats', icon: 'stats', label: 'nav.stats' },
  { to: '/settings', icon: 'settings', label: 'nav.settings' },
] as const;

const focusRing =
  'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-600';
const entryClass = `flex items-center gap-1.5 rounded-md px-2.5 py-2 text-sm font-medium whitespace-nowrap ${focusRing}`;

function Icon({ path }: { path: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      className="size-4 shrink-0"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d={path} />
    </svg>
  );
}

/**
 * The main menu, the same on every page. Entries that need the account lead to the sign-in page and back (the routes
 * do that). Below 1280 px it folds behind a button.
 * @param languageChoice false in the CV creator, where the language is the one of the CV and has its own switch.
 */
export function MainMenu({ languageChoice }: { languageChoice: boolean }) {
  const { t, i18n } = useTranslation();
  const status = useAuth((s) => s.status);
  const user = useAuth((s) => s.user);
  const signOut = useAuth((s) => s.signOut);
  const href = useRouterState({ select: (s) => s.location.href });
  const [open, setOpen] = useState(false);
  const toggle = useRef<HTMLButtonElement>(null);
  const contentId = useId();

  useEffect(() => {
    void useAuth.getState().init();
  }, []);

  const close = () => {
    setOpen(false);
  };

  return (
    <header
      className="border-b border-slate-200 bg-white text-slate-900 print:hidden"
      onKeyDown={(event) => {
        if (event.key === 'Escape' && open) {
          close();
          toggle.current?.focus();
        }
      }}
    >
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-2 xl:flex-nowrap">
        <span className="flex items-center gap-2 font-semibold">
          <span
            className="grid size-8 place-items-center rounded-lg bg-blue-700 text-xs font-extrabold text-white"
            aria-hidden="true"
          >
            CV
          </span>
          {t('landing.title')}
        </span>
        <button
          ref={toggle}
          type="button"
          className={`ml-auto rounded-md border border-slate-300 px-3 py-1.5 text-sm hover:bg-slate-100 xl:hidden ${focusRing}`}
          aria-expanded={open}
          aria-controls={contentId}
          onClick={() => {
            setOpen((on) => !on);
          }}
        >
          {t('nav.menu')}
        </button>
        <div
          id={contentId}
          className={`${open ? 'flex' : 'hidden'} w-full flex-col gap-3 pb-2 xl:flex xl:w-auto xl:min-w-0 xl:flex-1 xl:flex-row xl:items-center xl:pb-0`}
        >
          <nav
            aria-label={t('nav.main')}
            className="flex flex-col gap-1 xl:flex-1 xl:flex-row xl:items-center"
          >
            {entries.map(({ to, icon, label }) => (
              <Link
                key={to}
                to={to}
                className={entryClass}
                // An open offer belongs to Offers, an open CV to the creator, whatever the address says after the "?".
                activeOptions={{ includeSearch: false }}
                activeProps={{ className: 'bg-blue-50 text-blue-800' }}
                inactiveProps={{ className: 'text-slate-700 hover:bg-slate-100' }}
                onClick={close}
              >
                <Icon path={icons[icon]} />
                {t(label)}
              </Link>
            ))}
          </nav>
          <div className="flex items-center gap-3 text-sm">
            {languageChoice && (
              <select
                aria-label={t('landing.language')}
                className={`rounded border border-slate-300 bg-white px-2 py-1 ${focusRing}`}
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
            )}
            {status === 'signedIn' && user && (
              <>
                {/* Between 1280 and 1536 px there is room only for the entries. */}
                <span className="max-w-56 truncate text-slate-600 xl:sr-only 2xl:not-sr-only 2xl:truncate">
                  {t('nav.signedInAs', { name: user.name })}
                </span>
                <button
                  type="button"
                  className={`rounded-md border border-slate-300 px-3 py-1.5 whitespace-nowrap hover:bg-slate-100 ${focusRing}`}
                  onClick={() => {
                    close();
                    void signOut();
                  }}
                >
                  {t('nav.signOut')}
                </button>
              </>
            )}
            {status === 'signedOut' && (
              <Link
                to="/signin"
                search={{ redirect: href }}
                className={`rounded-md border border-slate-300 px-3 py-1.5 whitespace-nowrap hover:bg-slate-100 ${focusRing}`}
                onClick={close}
              >
                {t('nav.signIn')}
              </Link>
            )}
          </div>
        </div>
      </div>
    </header>
  );
}
