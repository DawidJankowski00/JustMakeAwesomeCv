import { useCallback, useEffect, useRef, useState } from 'react';
import { browser } from 'wxt/browser';
import type { AccountState, Draft } from '../shared/messages';
import { send } from '../shared/send';
import { watch } from '../shared/store';
import { useDocumentLanguage, useTranslation } from '../ui/hooks';
import { SignIn } from '../ui/SignIn';
import { initialValues } from './formValues';
import { OfferForm } from './OfferForm';

/** The tab this panel belongs to: from the panel's URL, or the active tab of the window. */
async function resolveTab(): Promise<number | null> {
  const fromUrl = Number(new URLSearchParams(window.location.search).get('tab'));
  if (Number.isInteger(fromUrl) && fromUrl > 0) {
    return fromUrl;
  }

  const [tab] = await browser.tabs.query({ active: true, currentWindow: true });
  return tab?.id ?? null;
}

export function App() {
  const { t, language, settings, loaded } = useTranslation();
  useDocumentLanguage(language);
  const [tabId, setTabId] = useState<number | null | undefined>(undefined);
  const [account, setAccount] = useState<AccountState | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  // A newer draft of the tab while the user is editing the form: applied only if the user agrees.
  const [incoming, setIncoming] = useState<Draft | null>(null);
  const edited = useRef(false);

  const loadAccount = useCallback(() => {
    void send({ type: 'account' }).then(setAccount);
  }, []);

  useEffect(() => {
    loadAccount();
    void resolveTab().then(setTabId);
  }, [loadAccount]);

  useEffect(() => {
    if (tabId === undefined || tabId === null) {
      return;
    }

    let active = true;
    void send({ type: 'draft', tabId }).then((value) => {
      if (active) {
        setDraft(value);
      }
    });
    // A new draft arrives when the user saves another offer in the same tab.
    const unwatch = watch('session', `draft.${String(tabId)}`, (value) => {
      const next = (value as Draft | undefined) ?? null;
      if (next && edited.current) {
        setIncoming(next);
      } else {
        edited.current = false;
        setIncoming(null);
        setDraft(next);
      }
    });
    return () => {
      active = false;
      unwatch();
    };
  }, [tabId]);

  return (
    <main className="space-y-4 p-4">
      <h1 className="text-lg font-semibold">{t('panel.title')}</h1>
      {account === null || tabId === undefined || !loaded ? null : account.user === null ? (
        <SignIn t={t} account={account} onSignedIn={loadAccount} />
      ) : draft === null ? (
        <p className="text-slate-700">{t('panel.empty')}</p>
      ) : (
        <>
          {incoming && (
            <div
              role="status"
              className="space-y-2 rounded-md border border-amber-300 bg-amber-50 p-3 text-amber-900"
            >
              <p>{t('panel.newDraft')}</p>
              <div className="flex gap-2">
                <button
                  type="button"
                  className="button-secondary"
                  onClick={() => {
                    edited.current = false;
                    setDraft(incoming);
                    setIncoming(null);
                  }}
                >
                  {t('panel.replace')}
                </button>
                <button
                  type="button"
                  className="button-secondary"
                  onClick={() => {
                    setIncoming(null);
                  }}
                >
                  {t('panel.keep')}
                </button>
              </div>
            </div>
          )}
          <OfferForm
            // A new draft starts a new form.
            key={draft.capturedAt}
            t={t}
            tabId={tabId}
            initial={initialValues(draft, settings)}
            unreadable={draft.offer === null}
            account={account}
            onSignedIn={loadAccount}
            onEdited={(value) => {
              edited.current = value;
            }}
          />
        </>
      )}
    </main>
  );
}
