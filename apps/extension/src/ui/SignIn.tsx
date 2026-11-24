import { useEffect, useId, useState, type SyntheticEvent } from 'react';
import { DEFAULT_LOCAL_PORT } from '../shared/config';
import type { Translate } from '../shared/i18n';
import type { Account, AccountState } from '../shared/messages';
import { send } from '../shared/send';
import { getSettings, isValidPort } from '../shared/settings';

interface Props {
  t: Translate;
  account: AccountState;
  onSignedIn: (user: Account) => void;
}

/** Sign-in: Entra External ID, development sign-in, or local-edition pairing code + port. */
export function SignIn({ t, account, onSignedIn }: Props) {
  const [email, setEmail] = useState(account.lastEmail ?? '');
  const [name, setName] = useState('');
  const [code, setCode] = useState('');
  const [port, setPort] = useState(String(DEFAULT_LOCAL_PORT));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const emailId = useId();
  const nameId = useId();
  const codeId = useId();
  const portId = useId();
  const development = account.mode === 'development';
  const local = account.mode === 'local';

  useEffect(() => {
    if (!local) {
      return;
    }

    void getSettings().then((settings) => {
      setPort(String(settings.localPort));
    });
  }, [local]);

  async function submit(event: SyntheticEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      let payload:
        { email?: string; name?: string; code?: string; port?: number } | Record<string, never> =
        {};

      if (local) {
        const parsedPort = Number(port.trim());
        if (!isValidPort(parsedPort)) {
          setError(t('local.invalidPort'));
          return;
        }

        payload = { code: code.trim(), port: parsedPort };
      } else if (development) {
        payload = { email: email.trim(), ...(name.trim() ? { name: name.trim() } : {}) };
      }

      const result = await send({ type: 'signIn', ...payload });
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

  const title = local
    ? account.disconnected
      ? t('local.reconnectTitle')
      : t('local.connectTitle')
    : t('signIn.title');

  return (
    <form
      onSubmit={(event) => void submit(event)}
      className="space-y-3"
      aria-labelledby={`${emailId}-title`}
    >
      <h2 id={`${emailId}-title`} className="text-base font-semibold">
        {title}
      </h2>
      <p className="text-slate-700">{local ? t('local.connectIntro') : t('signIn.intro')}</p>
      {local && account.disconnected && (
        <p role="status" className="rounded-md bg-amber-50 p-2 text-xs text-amber-900">
          {t('local.disconnected')}
        </p>
      )}
      {local && (
        <>
          <div>
            <label htmlFor={codeId} className="field-label">
              {t('local.code')}
            </label>
            <input
              id={codeId}
              required
              autoComplete="one-time-code"
              className="field-input font-mono uppercase tracking-wider"
              value={code}
              onChange={(event) => {
                setCode(event.target.value);
              }}
            />
          </div>
          <div>
            <label htmlFor={portId} className="field-label">
              {t('local.port')}
            </label>
            <input
              id={portId}
              type="number"
              min={1}
              max={65535}
              required
              className="field-input"
              value={port}
              onChange={(event) => {
                setPort(event.target.value);
              }}
            />
          </div>
        </>
      )}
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
        {busy
          ? local
            ? t('local.connecting')
            : t('signIn.busy')
          : local
            ? t('local.connect')
            : t('signIn.submit')}
      </button>
      {error && (
        <p role="alert" className="text-sm text-red-700">
          {error}
        </p>
      )}
    </form>
  );
}
