import { browser } from 'wxt/browser';
import { config, localOrigin } from '../shared/config';
import type { Account, AccountState, SignInResult } from '../shared/messages';
import { getSettings, isValidPort, saveSettings } from '../shared/settings';
import { read, remove, write } from '../shared/store';

/** Access token: session storage for cloud/dev, local storage for paired local edition. */
interface Session {
  accessToken: string;
  expiresAt: number;
}

/** The user; the refresh token (Entra only) stays in local storage until sign-out. */
interface StoredAccount extends Account {
  refreshToken?: string;
}

const SESSION = 'auth.session';
const LOCAL_SESSION = 'auth.localSession';
const LOCAL_DISCONNECTED = 'auth.localDisconnected';
const ACCOUNT = 'auth.account';
/** Tokens are renewed a minute before they expire. */
const SKEW_MS = 60_000;

export class SignInError extends Error {
  constructor(readonly code: string) {
    super(`Sign-in failed: ${code}`);
    this.name = 'SignInError';
  }
}

let refreshing: Promise<string | null> | null = null;

/** The access token, renewed with the refresh token when it has expired; null when signed out. */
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

  refreshing ??= refresh().finally(() => {
    refreshing = null;
  });
  return refreshing;
}

/** The API rejected the token: forget it, so the next call renews it or reports signed-out. */
export async function invalidateToken(): Promise<void> {
  if (config.auth === 'local') {
    await remove('local', LOCAL_SESSION);
    await write('local', LOCAL_DISCONNECTED, true);
    return;
  }

  await remove('session', SESSION);
}

export async function accountState(): Promise<AccountState> {
  const account = await read<StoredAccount>('local', ACCOUNT);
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
    let user: Account;
    if (config.auth === 'local') {
      user = await localPairSignIn(input);
    } else if (config.auth === 'entra') {
      user = await entraSignIn();
    } else {
      user = await developmentSignIn(input);
    }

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
  const account = await read<StoredAccount>('local', ACCOUNT);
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
  return (await read<StoredAccount>('local', ACCOUNT))?.email ?? null;
}

async function storeSession(account: StoredAccount, session: Session): Promise<Account> {
  await write('local', ACCOUNT, account);
  await write('session', SESSION, session);
  return { email: account.email, name: account.name };
}

async function refresh(): Promise<string | null> {
  const account = await read<StoredAccount>('local', ACCOUNT);
  if (config.auth !== 'entra' || !account?.refreshToken) {
    await remove('session', SESSION);
    return null;
  }

  let tokens: TokenResponse;
  try {
    tokens = await entraToken({ grant_type: 'refresh_token', refresh_token: account.refreshToken });
  } catch (error) {
    // Offline: keep the refresh token for later. Rejected: the session is over.
    if (error instanceof SignInError) {
      await signOut();
    }

    return null;
  }

  await storeSession(
    { ...account, refreshToken: tokens.refresh_token ?? account.refreshToken },
    toSession(tokens),
  );
  return tokens.access_token;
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

  await write('local', ACCOUNT, { email, name } satisfies StoredAccount);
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

interface TokenResponse {
  access_token: string;
  expires_in: number;
  refresh_token?: string;
  id_token?: string;
}

const toSession = (tokens: TokenResponse): Session => ({
  accessToken: tokens.access_token,
  expiresAt: Date.now() + tokens.expires_in * 1000,
});

const scopes = () =>
  ['openid', 'profile', 'offline_access', ...config.entraScopes.split(/\s+/)]
    .filter(Boolean)
    .join(' ');

/**
 * Entra External ID: authorization code flow with PKCE through `identity.launchWebAuthFlow`. The redirect
 * URI is `https://<extension-id>.chromiumapp.org/`, registered as a single-page application redirect.
 */
async function entraSignIn(): Promise<Account> {
  const verifier = base64Url(crypto.getRandomValues(new Uint8Array(32)));
  const challenge = base64Url(
    new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier))),
  );
  const state = base64Url(crypto.getRandomValues(new Uint8Array(16)));
  const redirectUri = browser.identity.getRedirectURL();

  const authorize = new URL(`${config.entraAuthority}/oauth2/v2.0/authorize`);
  authorize.search = new URLSearchParams({
    client_id: config.entraClientId,
    response_type: 'code',
    redirect_uri: redirectUri,
    scope: scopes(),
    code_challenge: challenge,
    code_challenge_method: 'S256',
    state,
    prompt: 'select_account',
  }).toString();

  let redirect: string | undefined;
  try {
    redirect = await browser.identity.launchWebAuthFlow({ url: authorize.href, interactive: true });
  } catch {
    throw new SignInError('cancelled');
  }

  // Some browsers resolve without a URL when the window is closed.
  if (!redirect) {
    throw new SignInError('cancelled');
  }

  const params = new URL(redirect).searchParams;
  if (params.get('state') !== state) {
    throw new SignInError('invalid_state');
  }

  const code = params.get('code');
  if (!code) {
    throw new SignInError(params.get('error') ?? 'no_code');
  }

  const tokens = await entraToken({
    grant_type: 'authorization_code',
    code,
    redirect_uri: redirectUri,
    code_verifier: verifier,
  });
  const claims = readClaims(tokens.id_token);
  const email = (claims.email ?? claims.preferred_username ?? '').toLowerCase();
  return storeSession(
    {
      email,
      name: claims.name ?? email,
      ...(tokens.refresh_token ? { refreshToken: tokens.refresh_token } : {}),
    },
    toSession(tokens),
  );
}

async function entraToken(params: Record<string, string>): Promise<TokenResponse> {
  const response = await fetch(`${config.entraAuthority}/oauth2/v2.0/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({ client_id: config.entraClientId, scope: scopes(), ...params }),
  });
  if (!response.ok) {
    const body = (await response.json().catch(() => ({}))) as { error?: string };
    throw new SignInError(body.error ?? `http_${String(response.status)}`);
  }

  return (await response.json()) as TokenResponse;
}

/** Display claims of the ID token (received directly from the token endpoint, so not verified here). */
function readClaims(idToken: string | undefined): {
  name?: string;
  email?: string;
  preferred_username?: string;
} {
  try {
    const payload = idToken?.split('.')[1] ?? '';
    const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
    return JSON.parse(new TextDecoder().decode(Uint8Array.from(json, (c) => c.charCodeAt(0)))) as {
      name?: string;
    };
  } catch {
    return {};
  }
}

function base64Url(bytes: Uint8Array): string {
  let text = '';
  for (const byte of bytes) {
    text += String.fromCharCode(byte);
  }

  return btoa(text).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
