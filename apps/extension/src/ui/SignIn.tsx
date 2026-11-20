import { useId, useState, type SyntheticEvent } from 'react';
import type { Translate } from '../shared/i18n';
import type { Account, AccountState } from '../shared/messages';
import { send } from '../shared/send';

interface Props {
  t: Translate;
  account: AccountState;
  onSignedIn: (user: Account) => void;
}

/** Sign-in: Entra External ID (a browser window) or, for a local API, the development sign-in. */
export function SignIn({ t, account, onSignedIn }: Props) {
  const [email, setEmail] = useState(account.lastEmail ?? '');
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const emailId = useId();
  const nameId = useId();
  const development = account.mode === 'development';

  async function submit(event: SyntheticEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const result = await send({
        type: 'signIn',
        ...(development
          ? { email: email.trim(), ...(name.trim() ? { name: name.trim() } : {}) }
          : {}),
      });
      if (result.ok) {
        onSignedIn(result.user);
      } else {
        setError(t('signIn.failed', { code: result.code }));
      }
    } catch {
      setError(t('signIn.failed', { code: 'invalid_input' }));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form
      onSubmit={(event) => void submit(event)}
      className="space-y-3"
      aria-labelledby={`${emailId}-title`}
    >
      <h2 id={`${emailId}-title`} className="text-base font-semibold">
        {t('signIn.title')}
      </h2>
      <p className="text-slate-700">{t('signIn.intro')}</p>
      {development && (
        <>
          <p className="rounded-md bg-amber-50 p-2 text-xs text-amber-900">{t('signIn.devHint')}</p>
          <div>
            <label htmlFor={emailId} className="field-label">
              {t('signIn.email')}
            </label>
            <input
              id={emailId}
              type="email"
              required
              autoComplete="email"
              className="field-input"
              value={email}
              onChange={(event) => {
                setEmail(event.target.value);
              }}
            />
          </div>
          <div>
            <label htmlFor={nameId} className="field-label">
              {t('signIn.name')}
            </label>
            <input
              id={nameId}
              autoComplete="name"
              className="field-input"
              value={name}
              onChange={(event) => {
                setName(event.target.value);
              }}
            />
          </div>
        </>
      )}
      <button type="submit" className="button-primary" disabled={busy}>
        {busy ? t('signIn.busy') : t('signIn.submit')}
      </button>
      {error && (
        <p role="alert" className="text-sm text-red-700">
          {error}
        </p>
      )}
    </form>
  );
}
