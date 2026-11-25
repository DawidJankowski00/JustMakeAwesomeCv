import { browser } from 'wxt/browser';
import { config, localOrigin } from '../shared/config';
import type { Account, AccountState, SignInResult } from '../shared/messages';
import { getSettings, isValidPort, saveSettings } from '../shared/settings';
import { read, remove, write } from '../shared/store';

/** Access token: session storage for development, local storage for paired local edition. */
interface Session {
  accessToken: string;
  expiresAt: number;
}

const SESSION = 'auth.session';
const LOCAL_SESSION = 'auth.localSession';
const LOCAL_DISCONNECTED = 'auth.localDisconnected';
const ACCOUNT = 'auth.account';
/** Tokens are considered expired a minute before their actual expiry. */
const SKEW_MS = 60_000;

export class SignInError extends Error {
  constructor(readonly code: string) {
    super(`Sign-in failed: ${code}`);
    this.name = 'SignInError';
  }
}

/** The access token, or null when signed out or expired. */
export async function getToken(): Promise<string | null> {
  if (config.auth === 'local') {
    const localSession = await read<Session>('local', LOCAL_SESSION);
    if (localSession && localSession.expiresAt - SKEW_MS > Date.now()) {
      return localSession.accessToken;
    }

    if (localSession) {
      await remove('local', LOCAL_SESSION);
      await write('local', LOCAL_DISCONNECTED, true);
    }

    return null;
  }

  const session = await read<Session>('session', SESSION);
  if (session && session.expiresAt - SKEW_MS > Date.now()) {
    return session.accessToken;
  }

  await remove('session', SESSION);
  return null;
}

/** The API rejected the token: forget it, so the next call reports signed-out. */
export async function invalidateToken(): Promise<void> {
  if (config.auth === 'local') {
    await remove('local', LOCAL_SESSION);
    await write('local', LOCAL_DISCONNECTED, true);
    return;
  }

  await remove('session', SESSION);
}

export async function accountState(): Promise<AccountState> {
  const account = await read<Account>('local', ACCOUNT);
  const token = await getToken();
  const disconnected =
    config.auth === 'local' && !token
      ? Boolean(await read<boolean>('local', LOCAL_DISCONNECTED))
      : false;
  return {
    mode: config.auth,
    user: token && account ? { email: account.email, name: account.name } : null,
    lastEmail: account?.email ?? null,
    ...(disconnected ? { disconnected: true } : {}),
  };
}

export async function signIn(input: {
  email?: string;
  name?: string;
  code?: string;
  port?: number;
}): Promise<SignInResult> {
  try {
    const user =
      config.auth === 'local' ? await localPairSignIn(input) : await developmentSignIn(input);
    return { ok: true, user };
  } catch (error) {
    return { ok: false, code: error instanceof SignInError ? error.code : 'network_error' };
  }
}

/**
 * Ends the session. When the session merely expired, the e-mail is kept to prefill the sign-in form;
 * an explicit sign-out (`forget`) removes the account too (the browser may be shared).
 */
export async function signOut(options: { forget?: boolean } = {}): Promise<void> {
  const account = await read<Account>('local', ACCOUNT);
  await remove('session', SESSION);
  await remove('local', LOCAL_SESSION);
  await remove('local', LOCAL_DISCONNECTED);
  if (options.forget) {
    await remove('local', ACCOUNT);
  } else if (account) {
    await write('local', ACCOUNT, { email: account.email, name: account.name });
  }
}

/** The e-mail of the account the stored data belongs to (signed in or not). */
export async function accountEmail(): Promise<string | null> {
  return (await read<Account>('local', ACCOUNT))?.email ?? null;
}

async function storeSession(account: Account, session: Session): Promise<Account> {
  await write('local', ACCOUNT, account);
  await write('session', SESSION, session);
  return { email: account.email, name: account.name };
}

/** Local edition pairing: exchanges an 8-character pairing code for a 1-year revocable token in local storage. */
async function localPairSignIn(input: { code?: string; port?: number }): Promise<Account> {
  const code = input.code?.trim().replace(/[-\s]/g, '').toUpperCase() ?? '';
  if (!code) {
    throw new SignInError('code_required');
  }

  if (input.port !== undefined) {
    if (!isValidPort(input.port)) {
      throw new SignInError('invalid_port');
    }

    await saveSettings({ localPort: input.port });
  }

  const { localPort } = await getSettings();
  const baseUrl = localOrigin(localPort);
  let runtimeId: string | undefined;
  try {
    runtimeId = browser.runtime.id || undefined;
  } catch {
    runtimeId = undefined;
  }
  const extensionOrigin = runtimeId ? `chrome-extension://${runtimeId}` : undefined;

  const response = await fetch(`${baseUrl}/api/v1/local/pair`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      code,
      ...(extensionOrigin ? { origin: extensionOrigin } : {}),
      name: 'Chrome Extension',
    }),
  });
  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as { code?: string };
    throw new SignInError(problem.code ?? `http_${String(response.status)}`);
  }

  const token = (await response.json()) as { accessToken: string; expiresAt: string };
  const claims = readClaims(token.accessToken);
  const email = (claims.email ?? '').toLowerCase();
  const name = claims.name?.trim() ? claims.name.trim() : 'Local User';

  await write('local', ACCOUNT, { email, name } satisfies Account);
  await write('local', LOCAL_SESSION, {
    accessToken: token.accessToken,
    expiresAt: Date.parse(token.expiresAt),
  } satisfies Session);
  await remove('local', LOCAL_DISCONNECTED);
  return { email, name };
}

/** Development sign-in of a local Development API: a token for any e-mail, no refresh. */
async function developmentSignIn(input: { email?: string; name?: string }): Promise<Account> {
  const email = input.email?.trim().toLowerCase();
  if (!email) {
    throw new SignInError('email_required');
  }

  const response = await fetch(`${config.apiUrl}/api/v1/dev/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, name: input.name?.trim() ? input.name.trim() : null }),
  });
  if (!response.ok) {
    throw new SignInError(`http_${String(response.status)}`);
  }

  const token = (await response.json()) as { accessToken: string; expiresAt: string };
  const name = input.name?.trim();
  return storeSession(
    { email, name: name?.length ? name : email },
    { accessToken: token.accessToken, expiresAt: Date.parse(token.expiresAt) },
  );
}

/** Display claims of the JWT (received directly from the local API, so not verified here). */
function readClaims(jwt: string | undefined): {
  name?: string;
  email?: string;
} {
  try {
    const payload = jwt?.split('.')[1] ?? '';
    const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
    return JSON.parse(new TextDecoder().decode(Uint8Array.from(json, (c) => c.charCodeAt(0)))) as {
      name?: string;
      email?: string;
    };
  } catch {
    return {};
  }
}
