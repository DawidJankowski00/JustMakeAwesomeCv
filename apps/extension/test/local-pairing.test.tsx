import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { readBuildConfig } from '../build-config';
import { api, withSession } from '../src/background/api';
import { accountState, getToken, signIn, signOut } from '../src/background/auth';
import { flushQueue, queueState, saveOffer } from '../src/background/save';
import { config, DEFAULT_LOCAL_PORT } from '../src/shared/config';
import { translator } from '../src/shared/i18n';
import { getSettings } from '../src/shared/settings';
import { read } from '../src/shared/store';
import { SignIn } from '../src/ui/SignIn';
import { server } from './server';

const CORS = {
  'Access-Control-Allow-Origin': '*',
  'Access-Control-Allow-Methods': 'GET, POST, PUT, DELETE, OPTIONS',
  'Access-Control-Allow-Headers': 'Authorization, Content-Type, Idempotency-Key',
};

const corsPreflight = (origin: string) =>
  http.options(`${origin}/*`, () => new HttpResponse(null, { status: 204, headers: CORS }));

function makeJwt(payload: Record<string, unknown>): string {
  const encode = (obj: Record<string, unknown>) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(payload)}.signature`;
}

describe('local build flavour and extension pairing', () => {
  const originalAuth = config.auth;

  afterEach(() => {
    config.auth = originalAuth;
  });

  it('configures local build mode with default port 47820 on 127.0.0.1', () => {
    const localConfig = readBuildConfig({ JMAC_AUTH: 'local' });
    expect(localConfig.auth).toBe('local');
    expect(localConfig.apiUrl).toBe(`http://127.0.0.1:${String(DEFAULT_LOCAL_PORT)}`);
    expect(localConfig.webUrl).toBe(`http://127.0.0.1:${String(DEFAULT_LOCAL_PORT)}`);
  });

  it('pairs with code + custom port, stores token in local storage, routes API calls to that port and handles 401', async () => {
    config.auth = 'local';
    const jwt = makeJwt({ sub: 'local|owner', name: 'Local Owner', email: 'owner@local.test' });
    let pairedBody: { code?: string; origin?: string; name?: string } | null = null;
    let meAuthorization: string | null = null;
    let rejectNext = false;

    server.use(
      corsPreflight('http://127.0.0.1:47901'),
      http.post('http://127.0.0.1:47901/api/v1/local/pair', async ({ request }) => {
        pairedBody = (await request.json()) as { code?: string; origin?: string; name?: string };
        return HttpResponse.json(
          {
            accessToken: jwt,
            expiresAt: new Date(Date.now() + 365 * 86_400_000).toISOString(),
            clientId: '00000000-0000-7000-8000-000000000099',
          },
          { headers: CORS },
        );
      }),
      http.get('http://127.0.0.1:47901/api/v1/offers/duplicates', ({ request }) => {
        meAuthorization = request.headers.get('Authorization');
        if (rejectNext) {
          return new HttpResponse(null, { status: 401, headers: CORS });
        }

        return HttpResponse.json({ match: null }, { headers: CORS });
      }),
    );

    const paired = await signIn({ code: 'abcd-2345', port: 47901 });
    expect(paired).toEqual({ ok: true, user: { name: 'Local Owner', email: 'owner@local.test' } });
    expect(pairedBody).toMatchObject({ code: 'ABCD2345', name: 'Chrome Extension' });
    expect((await getSettings()).localPort).toBe(47901);

    // Token lives in chrome.storage.local (persists across browser restarts).
    const stored = await read<{ accessToken: string }>('local', 'auth.localSession');
    expect(stored?.accessToken).toBe(jwt);
    expect(await getToken()).toBe(jwt);

    // API calls are routed to the configured port with the paired Bearer token.
    const okResult = await withSession(() =>
      api.GET('/api/v1/offers/duplicates', { params: { query: { url: 'https://justjoin.it/x' } } }),
    );
    expect(okResult).not.toBe('signedOut');
    expect(meAuthorization).toBe(`Bearer ${jwt}`);

    // On 401 (revoked client), the token is cleared and accountState reports disconnected for "Connect again".
    rejectNext = true;
    const revoked = await withSession(() =>
      api.GET('/api/v1/offers/duplicates', { params: { query: { url: 'https://justjoin.it/x' } } }),
    );
    expect(revoked).toBe('signedOut');
    expect(await getToken()).toBeNull();
    expect(await read('local', 'auth.localSession')).toBeUndefined();
    expect(await accountState()).toMatchObject({
      mode: 'local',
      user: null,
      disconnected: true,
    });

    // Explicit disconnect clears the disconnected notice too.
    await signOut({ forget: true });
    expect(await accountState()).toEqual({ mode: 'local', user: null, lastEmail: null });
  });

  it('keeps the offline queue working in local mode when the local API is temporarily unreachable', async () => {
    config.auth = 'local';
    const jwt = makeJwt({ name: 'Local Owner' });
    let offline = true;
    let receivedTitle: string | null = null;

    server.use(
      corsPreflight('http://127.0.0.1:47902'),
      http.post('http://127.0.0.1:47902/api/v1/local/pair', () =>
        HttpResponse.json(
          {
            accessToken: jwt,
            expiresAt: new Date(Date.now() + 86_400_000).toISOString(),
          },
          { headers: CORS },
        ),
      ),
      http.post('http://127.0.0.1:47902/api/v1/offers', async ({ request }) => {
        if (offline) {
          return HttpResponse.error();
        }

        const body = (await request.json()) as { title: string };
        receivedTitle = body.title;
        return HttpResponse.json(
          {
            id: '00000000-0000-7000-8000-000000000123',
            title: body.title,
            company: 'Acme',
            stage: 'Saved',
            appliedAt: null,
          },
          { status: 201, headers: CORS },
        );
      }),
    );

    expect((await signIn({ code: 'ABCD2345', port: 47902 })).ok).toBe(true);

    const queued = await saveOffer(
      {
        url: 'https://justjoin.it/job-offer/acme-dev',
        title: 'Queued Local Offer',
        company: 'Acme',
        location: null,
        workMode: 'Remote',
        salaryMin: null,
        salaryMax: null,
        salaryCurrency: null,
        salaryPeriod: null,
        salaryIsGross: null,
        descriptionText: null,
        applyUrl: null,
        cvLanguage: null,
        notes: null,
        stage: 'Saved',
      },
      '00000000-0000-7000-8000-000000000777',
      null,
    );
    expect(queued).toEqual({ kind: 'queued' });
    expect((await queueState()).pending).toBe(1);

    offline = false;
    const flushed = await flushQueue();
    expect(flushed.pending).toBe(0);
    expect(receivedTitle).toBe('Queued Local Offer');
  });

  it('shows "Connect again" in the popup SignIn form after a 401 disconnect', async () => {
    const user = userEvent.setup();
    const onSignedIn = vi.fn();
    const sendSpy = vi
      .spyOn(await import('../src/shared/send'), 'send')
      .mockResolvedValue({ ok: true, user: { name: 'Local Owner', email: '' } });

    render(
      <SignIn
        t={translator('en')}
        account={{ mode: 'local', user: null, lastEmail: null, disconnected: true }}
        onSignedIn={onSignedIn}
      />,
    );

    expect(screen.getByRole('heading', { name: 'Connect again' })).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('The connection ended');

    await user.type(screen.getByLabelText('Pairing code'), 'WXYZ2345');
    await user.click(screen.getByRole('button', { name: 'Connect' }));

    await waitFor(() => {
      expect(onSignedIn).toHaveBeenCalledWith({ name: 'Local Owner', email: '' });
    });
    expect(sendSpy).toHaveBeenCalledWith({
      type: 'signIn',
      code: 'WXYZ2345',
      port: DEFAULT_LOCAL_PORT,
    });
    sendSpy.mockRestore();
  });
});
