import { fireEvent, screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { FakeCvApi } from '../../test/fakeApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { desktopAppLink } from './desktopApp';
import { createAuthService, resetAuth, useAuth } from './index';
import { createLocalAuth, extractTicketFromHash, LocalTicketExchangeError } from './localAuth';

function makeJwt(payload: Record<string, unknown>): string {
  const encode = (obj: Record<string, unknown>) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(payload)}.signature`;
}

describe('localAuth', () => {
  beforeEach(async () => {
    localStorage.clear();
    window.history.replaceState(null, '', '/');
    await i18n.changeLanguage('en');
  });

  it('extracts ticket from URL hash fragments', () => {
    expect(extractTicketFromHash('#ticket=abc123')).toBe('abc123');
    expect(extractTicketFromHash('#foo=1&ticket=xyz_789')).toBe('xyz_789');
    expect(extractTicketFromHash('#ticket=')).toBeNull();
    expect(extractTicketFromHash('')).toBeNull();
  });

  it('exchanges a ticket from /signin#ticket=..., stores the token, strips the hash and navigates to returnTo', async () => {
    const api = new FakeCvApi();
    api.seed('Local CV', { settings: { lang: 'en' }, personal: { fullName: 'Ada' } });
    const jwt = makeJwt({ sub: 'local|owner', name: 'Ada Lovelace', email: 'ada@local.test' });
    let receivedTicket: string | null = null;

    server.use(
      http.post('*/api/v1/local/tickets/exchange', async ({ request }) => {
        const body = (await request.json()) as { ticket: string; name?: string };
        receivedTicket = body.ticket;
        return HttpResponse.json({
          accessToken: jwt,
          expiresAt: new Date(Date.now() + 30 * 86_400_000).toISOString(),
          clientId: '00000000-0000-7000-8000-000000000001',
        });
      }),
      ...api.handlers(),
    );

    window.history.replaceState(null, '', '/signin?redirect=%2Fcvs#ticket=one-time-ticket-1');
    resetAuth(createLocalAuth(''));

    await renderApp('/signin?redirect=%2Fcvs');

    expect(await screen.findByRole('link', { name: 'Local CV' })).toBeInTheDocument();
    expect(screen.getByText('Signed in as Ada Lovelace')).toBeInTheDocument();
    expect(receivedTicket).toBe('one-time-ticket-1');
    expect(window.location.hash).toBe('');
    expect(localStorage.getItem('jmac:auth:local')).toContain(jwt);
    expect(api.requests.at(-1)?.headers.get('Authorization')).toBe(`Bearer ${jwt}`);
  });

  it('restores a valid stored session and discards an expired one', async () => {
    const jwt = makeJwt({ name: 'Stored Owner' });
    localStorage.setItem(
      'jmac:auth:local',
      JSON.stringify({
        accessToken: jwt,
        expiresAt: new Date(Date.now() + 60_000).toISOString(),
        user: { name: 'Stored Owner', email: '' },
      }),
    );

    const auth = createLocalAuth('');
    expect(await auth.restore()).toEqual({ name: 'Stored Owner', email: '' });
    expect(await auth.getToken()).toBe(jwt);

    // Expired stored session is cleared.
    localStorage.setItem(
      'jmac:auth:local',
      JSON.stringify({
        accessToken: jwt,
        expiresAt: new Date(Date.now() - 1000).toISOString(),
        user: { name: 'Stored Owner', email: '' },
      }),
    );
    const expiredAuth = createLocalAuth('');
    expect(await expiredAuth.restore()).toBeNull();
    expect(localStorage.getItem('jmac:auth:local')).toBeNull();
  });

  it('rejects a reused or expired ticket, strips the hash and shows the desktop prompt without a sign-in form', async () => {
    server.use(
      http.post('*/api/v1/local/tickets/exchange', () =>
        HttpResponse.json({ code: 'invalid_local_ticket' }, { status: 401 }),
      ),
    );

    window.history.replaceState(null, '', '/signin#ticket=used-ticket');
    resetAuth(createLocalAuth(''));

    await renderApp('/signin');

    expect(
      await screen.findByRole('heading', { name: 'Sign in through the desktop app' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(
      'This sign-in link has expired or was already used.',
    );
    expect(window.location.hash).toBe('');
    expect(localStorage.getItem('jmac:auth:local')).toBeNull();
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Sign in' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Continue without an account' })).toHaveAttribute(
      'href',
      '/editor',
    );
  });

  it('shows the desktop prompt in EN and PL when a stored token is revoked (401)', async () => {
    const jwt = makeJwt({ name: 'Revoked Owner' });
    localStorage.setItem(
      'jmac:auth:local',
      JSON.stringify({
        accessToken: jwt,
        expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        user: { name: 'Revoked Owner', email: '' },
      }),
    );
    server.use(http.get('*/api/v1/cvs', () => new HttpResponse(null, { status: 401 })));
    resetAuth(createLocalAuth(''));

    await renderApp('/cvs');

    expect(
      await screen.findByRole('heading', { name: 'Sign in through the desktop app' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Your browser session expired or was signed out\./),
    ).toBeInTheDocument();
    expect(localStorage.getItem('jmac:auth:local')).toBeNull();
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();

    await i18n.changeLanguage('pl');
    await waitFor(() => {
      expect(
        screen.getByRole('heading', {
          name: 'Zaloguj się przez aplikację desktopową',
        }),
      ).toBeInTheDocument();
    });
  });

  it('signs in through the desktop app and returns to the page, also from another tab', async () => {
    resetAuth(createLocalAuth(''));
    const router = await renderApp('/signin?redirect=%2Feditor');

    const open = await screen.findByRole('link', { name: 'Sign in through the desktop app' });
    expect(open).toHaveAttribute('href', 'justmakeawsomecv://open-web?return=%2Feditor');
    fireEvent.click(open);
    expect(screen.getByRole('status')).toHaveTextContent(
      'start JustMakeAwsomeCv from the Start menu',
    );

    // The desktop app opened its own tab, which stored the session.
    const stored = JSON.stringify({
      accessToken: makeJwt({ name: 'Owner' }),
      expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
      user: { name: 'Owner', email: '' },
    });
    localStorage.setItem('jmac:auth:local', stored);
    window.dispatchEvent(new StorageEvent('storage', { key: 'other', newValue: 'x' }));
    expect(useAuth.getState().status).toBe('signedOut');
    window.dispatchEvent(new StorageEvent('storage', { key: 'jmac:auth:local', newValue: stored }));

    await waitFor(() => {
      expect(useAuth.getState().status).toBe('signedIn');
    });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/editor');
    });
  });

  it('never links the desktop app to another site', () => {
    expect(desktopAppLink('//evil.example')).toBe('justmakeawsomecv://open-web?return=%2Fcvs');
    expect(desktopAppLink('https://evil.example')).toBe(
      'justmakeawsomecv://open-web?return=%2Fcvs',
    );
  });

  it('throws LocalTicketExchangeError directly from provider when exchange fails', async () => {
    server.use(
      http.post('*/api/v1/local/tickets/exchange', () => new HttpResponse(null, { status: 401 })),
    );

    const auth = createLocalAuth('');
    await expect(auth.signIn({ returnTo: '/offers', ticket: 'bad' })).rejects.toBeInstanceOf(
      LocalTicketExchangeError,
    );
  });

  it('selects localAuth for local build modes', () => {
    const env = (values: Partial<ImportMetaEnv>) =>
      ({
        DEV: false,
        PROD: true,
        MODE: 'production',
        BASE_URL: '/',
        SSR: false,
        ...values,
      }) as ImportMetaEnv;

    expect(createAuthService(env({ VITE_AUTH_MODE: 'local' }))?.kind).toBe('local');
    expect(createAuthService(env({ MODE: 'local' }))?.kind).toBe('local');
    expect(createAuthService(env({ MODE: 'local-edition' }))?.kind).toBe('local');
  });
});
