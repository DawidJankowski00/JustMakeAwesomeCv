// @vitest-environment node
import { http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fakeBrowser } from 'wxt/testing/fake-browser';
import { accountState, getToken, invalidateToken, signIn } from '../src/background/auth';
import { config, type ExtensionConfig } from '../src/shared/config';
import { server } from './server';

const AUTHORITY = 'https://example.ciamlogin.com/example.onmicrosoft.com';
const REDIRECT = 'https://jcjjajnknigjogdgigefgijfmhfccgha.chromiumapp.org/';

const idToken = (claims: object) =>
  ['e30', Buffer.from(JSON.stringify(claims)).toString('base64url'), 'signature'].join('.');

const sha256 = async (text: string) =>
  Buffer.from(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text))).toString(
    'base64url',
  );

describe('Entra sign-in (authorization code + PKCE)', () => {
  let original: ExtensionConfig;
  let tokenRequests: URLSearchParams[];
  let tokenResponses: (() => Response)[];

  beforeEach(() => {
    original = { ...config };
    Object.assign(config, {
      auth: 'entra',
      entraClientId: 'client-id',
      entraAuthority: AUTHORITY,
      entraScopes: 'api://jmac/access',
    } satisfies Partial<ExtensionConfig>);

    tokenRequests = [];
    tokenResponses = [];
    server.use(
      http.post(`${AUTHORITY}/oauth2/v2.0/token`, async ({ request }) => {
        tokenRequests.push(new URLSearchParams(await request.text()));
        return (
          tokenResponses.shift()?.() ?? HttpResponse.json({ error: 'unexpected' }, { status: 500 })
        );
      }),
    );
    fakeBrowser.identity.getRedirectURL = vi.fn(() => REDIRECT);
  });

  afterEach(() => {
    Object.assign(config, original);
    vi.useRealTimers();
  });

  const tokens = (access: string, refresh = 'refresh-1') =>
    HttpResponse.json({
      access_token: access,
      expires_in: 3600,
      refresh_token: refresh,
      id_token: idToken({ name: 'Ada Lovelace', preferred_username: 'Ada@Example.com' }),
    });

  /** The authority redirects back with a code for the request it received. */
  const approve = (code = 'auth-code') => {
    const launch = vi.fn((details: { url: string }) => {
      const state = new URL(details.url).searchParams.get('state') ?? '';
      return Promise.resolve(`${REDIRECT}?code=${code}&state=${state}`);
    });
    fakeBrowser.identity.launchWebAuthFlow = launch;
    return launch;
  };

  it('signs in with a PKCE challenge the token request proves', async () => {
    const launch = approve();
    tokenResponses.push(() => tokens('access-1'));

    const result = await signIn({});

    expect(result).toEqual({
      ok: true,
      user: { email: 'ada@example.com', name: 'Ada Lovelace' },
    });
    const authorize = new URL(launch.mock.calls[0]?.[0].url ?? '');
    expect(`${authorize.origin}${authorize.pathname}`).toBe(`${AUTHORITY}/oauth2/v2.0/authorize`);
    expect(Object.fromEntries(authorize.searchParams)).toMatchObject({
      client_id: 'client-id',
      response_type: 'code',
      redirect_uri: REDIRECT,
      scope: 'openid profile offline_access api://jmac/access',
      code_challenge_method: 'S256',
    });

    const token = tokenRequests[0];
    expect(token?.get('grant_type')).toBe('authorization_code');
    expect(token?.get('code')).toBe('auth-code');
    expect(await sha256(token?.get('code_verifier') ?? '')).toBe(
      authorize.searchParams.get('code_challenge'),
    );
    expect(await getToken()).toBe('access-1');
  });

  it('rejects a redirect for another sign-in (state mismatch)', async () => {
    fakeBrowser.identity.launchWebAuthFlow = vi.fn(() =>
      Promise.resolve(`${REDIRECT}?code=stolen&state=other`),
    );

    expect(await signIn({})).toEqual({ ok: false, code: 'invalid_state' });
    expect(tokenRequests).toHaveLength(0);
  });

  it('reports a closed sign-in window', async () => {
    fakeBrowser.identity.launchWebAuthFlow = vi.fn(() =>
      Promise.reject(new Error('The user did not approve access.')),
    );

    expect(await signIn({})).toEqual({ ok: false, code: 'cancelled' });
  });

  it('reports a sign-in window closed without a redirect as cancelled', async () => {
    fakeBrowser.identity.launchWebAuthFlow = vi.fn(() => Promise.resolve(undefined));

    expect(await signIn({})).toEqual({ ok: false, code: 'cancelled' });
  });

  it('renews an expired access token with the refresh token', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    approve();
    tokenResponses.push(
      () => tokens('access-1', 'refresh-1'),
      () => tokens('access-2', 'refresh-2'),
    );
    await signIn({});

    vi.setSystemTime(Date.now() + 3600_000);

    expect(await getToken()).toBe('access-2');
    expect(tokenRequests[1]?.get('grant_type')).toBe('refresh_token');
    expect(tokenRequests[1]?.get('refresh_token')).toBe('refresh-1');
  });

  it('renews the token once for concurrent calls', async () => {
    approve();
    tokenResponses.push(
      () => tokens('access-1'),
      () => tokens('access-2'),
    );
    await signIn({});
    await invalidateToken();

    const all = await Promise.all([getToken(), getToken(), getToken()]);

    expect(all).toEqual(['access-2', 'access-2', 'access-2']);
    expect(tokenRequests).toHaveLength(2);
  });

  it('ends the session when the refresh token is rejected, but not when offline', async () => {
    approve();
    tokenResponses.push(() => tokens('access-1'));
    await signIn({});
    await invalidateToken();

    tokenResponses.push(() => HttpResponse.error());
    expect(await getToken()).toBeNull();
    // Offline: the refresh token is kept for later.
    tokenResponses.push(() => tokens('access-3'));
    expect(await getToken()).toBe('access-3');

    await invalidateToken();
    tokenResponses.push(() => HttpResponse.json({ error: 'invalid_grant' }, { status: 400 }));
    expect(await getToken()).toBeNull();
    expect(await accountState()).toEqual({
      mode: 'entra',
      user: null,
      lastEmail: 'ada@example.com',
    });
  });
});
