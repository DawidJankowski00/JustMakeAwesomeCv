import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { createAuthService, resetAuth } from '../../shared/auth';
import { createDevAuth } from '../../shared/auth/devAuth';
import { safeReturnPath } from '../../shared/auth/returnPath';
import { FakeCvApi } from '../../test/fakeApi';
import { fakeAuth } from '../../test/auth';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

describe('sign-in', () => {
  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
  });

  it('sends signed-out users to the sign-in page and back after a development sign-in', async () => {
    const user = userEvent.setup();
    const api = new FakeCvApi();
    api.seed('Backend CV', { settings: { lang: 'en' }, personal: { fullName: 'Ada' } });
    server.use(
      http.post('*/api/v1/dev/token', async ({ request }) => {
        const body = (await request.json()) as { email: string; name: string | null };
        expect(body).toEqual({ email: 'ada@example.com', name: 'Ada' });
        return HttpResponse.json({
          accessToken: 'dev-token',
          expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        });
      }),
      ...api.handlers(),
    );
    resetAuth(createDevAuth(''));

    const router = await renderApp('/cvs');

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.search).toEqual({ redirect: '/cvs' });
    await user.type(screen.getByLabelText('E-mail'), 'ada@example.com');
    await user.type(screen.getByLabelText('Display name (optional)'), 'Ada');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByRole('link', { name: 'Backend CV' })).toBeInTheDocument();
    expect(screen.getByText('Signed in as Ada')).toBeInTheDocument();
    expect(api.requests.at(-1)?.headers.get('Authorization')).toBe('Bearer dev-token');
  });

  it('asks to sign in again when the API rejects the token', async () => {
    server.use(http.get('*/api/v1/cvs', () => new HttpResponse(null, { status: 401 })));
    fakeAuth();

    await renderApp('/cvs');

    expect(await screen.findByText('Your session has ended. Sign in again.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Sign in' })).toBeInTheDocument();
  });

  it('signs out from the account pages', async () => {
    const user = userEvent.setup();
    server.use(...new FakeCvApi().handlers());
    fakeAuth();
    await renderApp('/cvs');

    await user.click(await screen.findByRole('button', { name: 'Sign out' }));

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Sign in' })).toBeInTheDocument();
    });
  });

  it('accepts only same-site return paths', () => {
    expect(safeReturnPath('/editor/cv-1?x=1')).toBe('/editor/cv-1?x=1');
    expect(safeReturnPath('//evil.example/path')).toBe('/cvs');
    expect(safeReturnPath('https://evil.example')).toBe('/cvs');
    expect(safeReturnPath('/\\evil.example')).toBe('/cvs');
    expect(safeReturnPath(undefined)).toBe('/cvs');
    expect(safeReturnPath('/signin?redirect=/cvs')).toBe('/cvs');
    expect(safeReturnPath('/signin')).toBe('/cvs');
    expect(safeReturnPath('/signing-tips')).toBe('/signing-tips');
  });

  it('picks the sign-in method from the build configuration', () => {
    const env = (values: Partial<ImportMetaEnv>) =>
      ({
        DEV: false,
        PROD: true,
        MODE: 'production',
        BASE_URL: '/',
        SSR: false,
        ...values,
      }) as ImportMetaEnv;

    expect(createAuthService(env({}))).toBeNull();
    expect(createAuthService(env({ VITE_DEV_SIGN_IN: 'true' }))?.kind).toBe('development');
    expect(
      createAuthService(
        env({
          VITE_AUTH_CLIENT_ID: '00000000-0000-0000-0000-000000000001',
          VITE_AUTH_AUTHORITY: 'https://tenant.ciamlogin.com/tenant-id/v2.0',
        }),
      )?.kind,
    ).toBe('msal');
  });
});
