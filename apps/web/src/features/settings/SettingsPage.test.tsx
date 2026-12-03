import { screen, waitFor, within } from '@testing-library/react';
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

  describe('AI models', () => {
    const features = (chosen: Record<string, string | null> = {}) => [
      {
        feature: 'extraction',
        defaultModel: 'gemini-flash-lite-latest',
        chosenModel: chosen.extraction ?? null,
      },
      {
        feature: 'tailoring',
        defaultModel: 'gemini-flash-latest',
        chosenModel: chosen.tailoring ?? null,
      },
      {
        feature: 'projects',
        defaultModel: 'gemini-flash-latest',
        chosenModel: chosen.projects ?? null,
      },
    ];
    const available = [
      { id: 'gemini-a', displayName: 'Gemini A', thinking: false },
      { id: 'gemini-b', displayName: 'gemini-b', thinking: true },
    ];

    function serveSettings() {
      server.use(
        http.get('*/api/v1/local/settings/ai', () =>
          HttpResponse.json({ configured: true, dailyRequestQuota: 1000 }),
        ),
      );
    }

    it('chooses a model per feature and goes back to the default', async () => {
      const user = userEvent.setup();
      const chosen: Record<string, string | null> = {};
      const sent: unknown[] = [];
      serveSettings();
      server.use(
        http.get('*/api/v1/local/settings/ai/models', () =>
          HttpResponse.json({ status: 'ok', available, features: features(chosen) }),
        ),
        http.put('*/api/v1/local/settings/ai/models', async ({ request }) => {
          const body = (await request.json()) as { feature: string; model: string | null };
          sent.push(body);
          chosen[body.feature] = body.model;
          return HttpResponse.json({ status: 'ok', available, features: features(chosen) });
        }),
      );

      await renderApp('/settings');

      const reading = await screen.findByLabelText('Reading offers');
      expect(reading).toHaveValue('');
      expect(
        within(reading)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Default (gemini-flash-lite-latest)', 'Gemini A (gemini-a)', 'gemini-b']);
      expect(screen.queryByText(/were not checked with the app/)).not.toBeInTheDocument();

      await user.selectOptions(reading, 'gemini-a');
      expect(await screen.findByText('Reading offers: Gemini A (gemini-a).')).toBeInTheDocument();
      expect(screen.getByLabelText('Reading offers')).toHaveValue('gemini-a');
      expect(screen.getByText(/were not checked with the app/)).toBeInTheDocument();

      await user.selectOptions(screen.getByLabelText('Reading offers'), '');
      expect(
        await screen.findByText('Reading offers: Default (gemini-flash-lite-latest).'),
      ).toBeInTheDocument();
      expect(sent).toEqual([
        { feature: 'extraction', model: 'gemini-a' },
        { feature: 'extraction', model: null },
      ]);
    });

    it('says why the list is empty and keeps a saved model visible', async () => {
      serveSettings();
      server.use(
        http.get('*/api/v1/local/settings/ai/models', () =>
          HttpResponse.json({
            status: 'invalid_key',
            available: [],
            features: features({ projects: 'gemini-gone' }),
          }),
        ),
      );

      await renderApp('/settings');

      expect(
        await screen.findByText(
          'The list of models could not be read: Gemini rejected this API key.',
        ),
      ).toBeInTheDocument();
      expect(screen.getByLabelText('Describing projects')).toHaveValue('gemini-gone');
    });

    it('shows a refused choice and reads the list again', async () => {
      const user = userEvent.setup();
      let reads = 0;
      serveSettings();
      server.use(
        http.get('*/api/v1/local/settings/ai/models', () => {
          reads += 1;
          return HttpResponse.json({ status: 'ok', available, features: features() });
        }),
        http.put('*/api/v1/local/settings/ai/models', () =>
          HttpResponse.json({ code: 'unknown_ai_model', detail: 'no' }, { status: 400 }),
        ),
      );

      await renderApp('/settings');
      await user.selectOptions(await screen.findByLabelText('Tailoring CVs'), 'gemini-b');

      expect(
        await screen.findByText(
          'Gemini no longer offers this model to your key; the previous choice stays.',
        ),
      ).toBeInTheDocument();
      expect(screen.getByLabelText('Tailoring CVs')).toHaveValue('');
      await waitFor(() => {
        expect(reads).toBe(2);
      });
    });
  });
});
