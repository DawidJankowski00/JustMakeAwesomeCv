import { Link, useNavigate } from '@tanstack/react-router';
import { useEffect, useId, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../../shared/auth';
import { desktopAppLink } from '../../shared/auth/desktopApp';
import { extractTicketFromHash, STORAGE_KEY } from '../../shared/auth/localAuth';
import { safeReturnPath } from '../../shared/auth/returnPath';

const input =
  'mt-1 w-full rounded-md border border-slate-300 px-3 py-2 focus-visible:outline-2 focus-visible:outline-blue-600';
const primary =
  'rounded-md bg-blue-700 px-4 py-2 font-semibold text-white hover:bg-blue-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-700 disabled:opacity-60';

export function SignInPage({ redirect }: { redirect?: string | undefined }) {
  const { t } = useTranslation();
  const status = useAuth((s) => s.status);
  const service = useAuth((s) => s.service);
  const expired = useAuth((s) => s.expired);
  const ticketFailed = useAuth((s) => s.ticketFailed);
  const signIn = useAuth((s) => s.signIn);
  const navigate = useNavigate();
  const returnTo = safeReturnPath(redirect);
  const [email, setEmail] = useState('');
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const [opening, setOpening] = useState(false);
  const emailId = useId();
  const nameId = useId();
  const isLocal = service?.kind === 'local';

  useEffect(() => {
    void useAuth.getState().init();
  }, []);

  useEffect(() => {
    if (!isLocal || status === 'loading' || typeof window === 'undefined') {
      return;
    }

    const hashTicket = extractTicketFromHash(window.location.hash);
    if (!hashTicket) {
      return;
    }

    void signIn(returnTo, undefined, hashTicket).catch(() => {
      // Failure state is tracked in useAuth.ticketFailed.
    });
  }, [isLocal, status, signIn, returnTo]);

  // The desktop app opens its own tab: this one signs in with it.
  useEffect(() => {
    if (!isLocal) {
      return;
    }

    const onStorage = (event: StorageEvent) => {
      if (event.key === STORAGE_KEY && event.newValue) {
        void useAuth.getState().recheck();
      }
    };
    window.addEventListener('storage', onStorage);
    return () => {
      window.removeEventListener('storage', onStorage);
    };
  }, [isLocal]);

  useEffect(() => {
    if (status === 'signedIn') {
      void navigate({ to: returnTo });
    }
  }, [status, navigate, returnTo]);

  const submit = async (event?: SyntheticEvent) => {
    event?.preventDefault();
    setBusy(true);
    setFailed(false);
    try {
      await signIn(returnTo, service?.kind === 'development' ? { email, name } : undefined);
    } catch {
      setFailed(true);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="min-h-screen bg-slate-50 px-4 py-16 text-slate-900">
      <main className="mx-auto max-w-md rounded-xl border border-slate-200 bg-white p-8 shadow-sm">
        <h1 className="text-2xl font-bold">{t(isLocal ? 'signin.local.title' : 'signin.title')}</h1>
        <p className="mt-2 text-slate-600">{t(isLocal ? 'signin.local.body' : 'signin.intro')}</p>

        {expired && (
          <p role="status" className="mt-4 rounded-md bg-amber-50 p-3 text-amber-900">
            {t(isLocal ? 'signin.local.expired' : 'signin.expired')}
          </p>
        )}

        {isLocal && ticketFailed && (
          <p role="alert" className="mt-4 rounded-md bg-red-50 p-3 text-red-800">
            {t('signin.local.ticketFailed')}
          </p>
        )}

        {status === 'loading' && (
          <p className="mt-6" aria-busy="true">
            {t('cvs.loading')}
          </p>
        )}

        {status === 'unavailable' && <p className="mt-6">{t('signin.unavailable')}</p>}

        {status === 'signedOut' && isLocal && (
          <div className="mt-6 space-y-3">
            <a
              href={desktopAppLink(returnTo)}
              className={`${primary} block text-center`}
              onClick={() => {
                setOpening(true);
              }}
            >
              {t('signin.local.open')}
            </a>
            <p role="status" className="text-sm text-slate-600">
              {opening ? t('signin.local.opening') : t('signin.local.openHint')}
            </p>
          </div>
        )}

        {status === 'signedOut' && service?.kind === 'development' && (
          <form className="mt-6 space-y-4" onSubmit={(event) => void submit(event)}>
            <div className="rounded-md bg-slate-100 p-3 text-sm text-slate-700">
              <strong>{t('signin.dev.title')}.</strong> {t('signin.dev.note')}
            </div>
            <div>
              <label htmlFor={emailId} className="text-sm font-medium">
                {t('signin.email')}
              </label>
              <input
                id={emailId}
                className={input}
                type="email"
                required
                autoComplete="email"
                value={email}
                onChange={(event) => {
                  setEmail(event.target.value);
                }}
              />
            </div>
            <div>
              <label htmlFor={nameId} className="text-sm font-medium">
                {t('signin.name')}
              </label>
              <input
                id={nameId}
                className={input}
                autoComplete="name"
                value={name}
                onChange={(event) => {
                  setName(event.target.value);
                }}
              />
            </div>
            <button type="submit" className={`${primary} w-full`} disabled={busy}>
              {t('signin.submit')}
            </button>
          </form>
        )}

        {!isLocal && failed && (
          <p role="alert" className="mt-4 text-red-700">
            {t('signin.failed')}
          </p>
        )}

        <Link to="/editor" className="mt-6 inline-block text-sm text-blue-700 underline">
          {t('signin.guest')}
        </Link>
      </main>
    </div>
  );
}
