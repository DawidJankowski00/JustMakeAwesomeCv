import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

describe('settings page (Gemini API key)', () => {
  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    fakeAuth();
  });

  it('shows status, saves, tests and removes the Gemini API key', async () => {
    const user = userEvent.setup();
    let configured = false;
    const savedPayloads: (string | null)[] = [];
    const testedPayloads: (string | null)[] = [];

    server.use(
      http.get('*/api/v1/local/settings/ai', () =>
        HttpResponse.json({ configured, dailyRequestQuota: 1000 }),
      ),
      http.put('*/api/v1/local/settings/ai', async ({ request }) => {
        const body = (await request.json()) as { apiKey: string | null };
        savedPayloads.push(body.apiKey);
        configured = Boolean(body.apiKey);
        return HttpResponse.json({ configured, dailyRequestQuota: 1000 });
      }),
      http.post('*/api/v1/local/settings/ai/test', async ({ request }) => {
        const body = (await request.json()) as { apiKey: string | null };
        testedPayloads.push(body.apiKey);
        return HttpResponse.json(
          body.apiKey === 'bad-key'
            ? { ok: false, status: 'invalid_key' }
            : { ok: true, status: 'ok' },
        );
      }),
    );

    await renderApp('/settings');

    expect(await screen.findByText('No Gemini API key is configured.')).toBeInTheDocument();
    expect(screen.getByText('Daily AI request limit: 1000.')).toBeInTheDocument();

    const input = screen.getByLabelText('Gemini API key');
    await user.type(input, 'my-secret-gemini-key');
    await user.click(screen.getByRole('button', { name: 'Save key' }));

    expect(await screen.findByText('Gemini API key saved.')).toBeInTheDocument();
    expect(screen.getByText('A Gemini API key is saved on this computer.')).toBeInTheDocument();
    expect(input).toHaveValue('');
    expect(savedPayloads).toEqual(['my-secret-gemini-key']);

    await user.click(screen.getByRole('button', { name: 'Test' }));
    expect(await screen.findByText('Gemini API key works.')).toBeInTheDocument();
    expect(testedPayloads).toEqual([null]);

    await user.type(input, 'bad-key');
    await user.click(screen.getByRole('button', { name: 'Test' }));
    expect(await screen.findByText('Gemini rejected this API key.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Remove' }));
    expect(await screen.findByText('Gemini API key removed.')).toBeInTheDocument();
    expect(screen.getByText('No Gemini API key is configured.')).toBeInTheDocument();
    expect(savedPayloads).toEqual(['my-secret-gemini-key', null]);
  });

  it('explains when the API is not the local edition (404)', async () => {
    server.use(
      http.get('*/api/v1/local/settings/ai', () => new HttpResponse(null, { status: 404 })),
    );

    await renderApp('/settings');

    expect(
      await screen.findByText('Gemini API key settings are only available in the local edition.'),
    ).toBeInTheDocument();
  });

  it.each([
    ['unavailable', 'Could not connect to Gemini. Check the internet connection.'],
    [
      'model_unavailable',
      'Gemini does not offer the AI model set in the app to this key. The details are in the log (logs folder).',
    ],
    ['region_unsupported', "Gemini's free API is not available where you are."],
    [
      'request_rejected',
      'Gemini refused the test request, not the key. The details are in the log (logs folder).',
    ],
    ['provider_error', 'Gemini could not answer right now; try again later.'],
  ])('says why the test failed (%s)', async (status, text) => {
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/local/settings/ai', () =>
        HttpResponse.json({ configured: true, dailyRequestQuota: 1000 }),
      ),
      http.post('*/api/v1/local/settings/ai/test', () => HttpResponse.json({ ok: false, status })),
    );

    await renderApp('/settings');
    await user.click(await screen.findByRole('button', { name: 'Test' }));

    expect(await screen.findByText(text)).toBeInTheDocument();
  });
});
