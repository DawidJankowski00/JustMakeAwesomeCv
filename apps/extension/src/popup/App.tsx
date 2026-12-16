import { useCallback, useEffect, useState } from 'react';
import { browser } from 'wxt/browser';
import { config, localOrigin } from '../shared/config';
import { formatDate, stageKey } from '../shared/i18n';
import type { AccountState, NewVersion, QueueState, RecentOffer } from '../shared/messages';
import { send } from '../shared/send';
import { useDocumentLanguage, useTranslation } from '../ui/hooks';
import { SignIn } from '../ui/SignIn';

/** Account, offers waiting to be sent and recently saved offers. */
export function App() {
  const { t, language, settings } = useTranslation();
  useDocumentLanguage(language);
  const [account, setAccount] = useState<AccountState | null>(null);
  const [queue, setQueue] = useState<QueueState | null>(null);
  const [recent, setRecent] = useState<RecentOffer[]>([]);
  const [newVersion, setNewVersion] = useState<NewVersion | null>(null);
  const webUrl = config.auth === 'local' ? localOrigin(settings.localPort) : config.webUrl;

  const load = useCallback(() => {
    void send({ type: 'account' }).then(setAccount);
    void send({ type: 'queue' }).then(setQueue);
    void send({ type: 'recent' }).then(setRecent);
    void send({ type: 'newVersion' }).then(setNewVersion);
  }, []);

  useEffect(load, [load]);

  return (
    <main className="w-80 space-y-4 p-4">
      <header className="flex items-center justify-between gap-2">
        <h1 className="text-base font-semibold">JustMakeAwsomeCv</h1>
        <button
          type="button"
          className="link text-xs"
          onClick={() => void browser.runtime.openOptionsPage()}
        >
          {t('popup.settings')}
        </button>
      </header>

      {account &&
        (account.user ? (
          <section className="flex items-center justify-between gap-2">
            <p className="text-slate-700">{t('account.signedInAs', { name: account.user.name })}</p>
            <button
              type="button"
              className="button-secondary"
              onClick={() => void send({ type: 'signOut' }).then(setAccount)}
            >
              {account.mode === 'local' ? t('local.disconnect') : t('account.signOut')}
            </button>
          </section>
        ) : (
          <SignIn t={t} account={account} onSignedIn={load} />
        ))}

      {newVersion && (
        <section className="space-y-2 rounded-md border border-amber-300 bg-amber-50 p-3">
          <h2 className="text-sm font-semibold text-amber-900">
            {t('popup.newVersion', { version: newVersion.version })}
          </h2>
          <p className="break-words text-amber-900">
            {t('popup.newVersionAccess', { access: newVersion.access.join(', ') })}
          </p>
          <button
            type="button"
            className="button-secondary"
            onClick={() => void send({ type: 'acceptNewVersion' })}
          >
            {t('popup.newVersionAccept')}
          </button>
        </section>
      )}

      {queue && (queue.pending > 0 || queue.failed.length > 0) && (
        <section className="space-y-2 rounded-md border border-amber-300 bg-amber-50 p-3">
          {queue.pending > 0 && (
            <div className="flex items-center justify-between gap-2">
              <p className="text-amber-900">{t('popup.queue', { count: queue.pending })}</p>
              <button
                type="button"
                className="button-secondary"
                onClick={() => void send({ type: 'flush' }).then(setQueue).then(load)}
              >
                {t('popup.retry')}
              </button>
            </div>
          )}
          {queue.failed.length > 0 && (
            <ul className="space-y-1">
              {queue.failed.map((item) => (
                <li key={item.key} className="flex items-center justify-between gap-2">
                  <span className="text-xs text-red-800">
                    {t('popup.failed', {
                      title: item.title,
                      company: item.company,
                      error: item.error,
                    })}
                  </span>
                  <button
                    type="button"
                    className="button-secondary"
                    onClick={() => void send({ type: 'discard', key: item.key }).then(setQueue)}
                  >
                    {t('popup.discard')}
                  </button>
                </li>
              ))}
            </ul>
          )}
        </section>
      )}

      <section className="space-y-2">
        <h2 className="text-sm font-semibold">{t('popup.recent')}</h2>
        {recent.length === 0 ? (
          <p className="text-slate-600">{t('popup.noRecent')}</p>
        ) : (
          <ul className="space-y-1">
            {recent.map((offer) => (
              <li key={offer.id}>
                <a
                  className="link"
                  href={`${webUrl}/offers/${offer.id}`}
                  target="_blank"
                  rel="noreferrer"
                >
                  {offer.title}
                </a>
                <span className="block text-xs text-slate-600">
                  {offer.company} · {t(stageKey(offer.stage))} ·{' '}
                  {formatDate(language, offer.savedAt)}
                </span>
              </li>
            ))}
          </ul>
        )}
      </section>

      <footer className="space-y-1 border-t border-slate-200 pt-3 text-xs text-slate-600">
        <p>{t('popup.shortcut')}</p>
        <a className="link" href={webUrl} target="_blank" rel="noreferrer">
          {t('popup.openApp')}
        </a>
      </footer>
    </main>
  );
}
