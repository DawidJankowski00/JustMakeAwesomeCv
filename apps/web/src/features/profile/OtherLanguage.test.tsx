import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeProfileApi } from '../../test/fakeProfileApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

interface Text {
  key: string;
  from: string;
  text: string;
}

// Lazy routes load slowly on a cold CI runner.
describe('the other language of profile texts', { timeout: 20_000 }, () => {
  let api: FakeProfileApi;
  let asked: Text[][];

  /** The AI's answer for each text: a translation, or none with what it changed. */
  const answer = (translate: (text: Text) => string | { missing: string[]; added: string[] }) => {
    server.use(
      http.post('*/api/v1/ai/translate', async ({ request }) => {
        const { texts } = (await request.json()) as { texts: Text[] };
        asked.push(texts);
        return HttpResponse.json({
          texts: texts.map((text) => {
            const result = translate(text);
            const to = text.from === 'pl' ? 'en' : 'pl';
            return typeof result === 'string'
              ? { key: text.key, to, text: result, missing: [], added: [] }
              : { key: text.key, to, text: null, ...result };
          }),
          source: {
            provider: 'Gemini',
            model: 'm',
            promptVersion: 'translate-entry/v1',
            cached: false,
          },
        });
      }),
    );
  };

  const sent = (method: string, path: string) =>
    api.requests.filter((r) => r.method === method && r.url.pathname === path);

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    api = new FakeProfileApi();
    server.use(...api.handlers());
    fakeAuth();
    asked = [];
  });

  const editPosition = async () => {
    const job = api.seedExperience({
      role: 'Developer',
      company: 'Acme',
      bullets: [
        { id: null, textPl: 'Skróciłem budowanie o 50%', textEn: null },
        { id: null, textPl: 'Migracja do .NET 8', textEn: 'Migrated to .NET 8' },
      ],
    });
    await renderApp('/profile?section=experiences');
    const user = userEvent.setup();
    await user.click(
      await screen.findByRole('button', { name: 'Edit Developer — Acme' }, { timeout: 10_000 }),
    );
    return { job, user, form: screen.getByRole('form', { name: 'Edit: Developer — Acme' }) };
  };

  it('proposes the empty language of a field, and only saving the form saves it', async () => {
    answer(() => 'Cut the build time by 50%');
    const { job, user, form } = await editPosition();

    // Only the empty field whose other language has text gets the button.
    expect(
      within(form).queryByRole('button', { name: 'Propose English: Bullet 2 (English)' }),
    ).toBeNull();
    await user.click(
      within(form).getByRole('button', { name: 'Propose English: Bullet 1 (English)' }),
    );

    expect(
      await within(form).findByText(
        'Proposed by AI from the other language. Check it before you save.',
      ),
    ).toBeVisible();
    expect(within(form).getByLabelText('Bullet 1 (English)')).toHaveValue(
      'Cut the build time by 50%',
    );
    expect(asked).toEqual([
      [expect.objectContaining({ from: 'pl', text: 'Skróciłem budowanie o 50%' })],
    ]);
    expect(within(form).getByRole('status')).toHaveTextContent(
      'Proposals: 1 of 1. Nothing is saved until you save.',
    );
    expect(sent('PUT', `/api/v1/profile/experiences/${job.id}`)).toHaveLength(0);

    await user.clear(within(form).getByLabelText('Bullet 1 (English)'));
    await user.type(
      within(form).getByLabelText('Bullet 1 (English)'),
      'Halved the build time (50%)',
    );
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"Developer — Acme" saved.')).toBeVisible();
    const body = sent('PUT', `/api/v1/profile/experiences/${job.id}`)[0]?.body as {
      bullets: { textPl: string | null; textEn: string | null }[];
    };
    expect(body.bullets[0]).toEqual(
      expect.objectContaining({
        textPl: 'Skróciłem budowanie o 50%',
        textEn: 'Halved the build time (50%)',
      }),
    );
  });

  it('names every button of the form with the text it shows', async () => {
    const { form } = await editPosition();

    // Speech input finds a button by its visible text, so the accessible name has to contain it.
    const named = within(form)
      .getAllByRole('button')
      .filter((button) => button.hasAttribute('aria-label') && /\p{L}/u.test(button.textContent));

    expect(named.map((button) => button.textContent)).toContain('Propose English');
    for (const button of named) {
      expect(button.getAttribute('aria-label')).toContain(button.textContent);
    }
  });

  it('says what a refused proposal changed and leaves the field empty', async () => {
    answer(() => ({ missing: ['50'], added: ['40'] }));
    const { user, form } = await editPosition();

    await user.click(
      within(form).getByRole('button', { name: 'Propose English: Bullet 1 (English)' }),
    );

    expect(
      await within(form).findByText(
        'No proposal: the translation changed 50, 40. Write it yourself or try again.',
      ),
    ).toBeVisible();
    expect(within(form).getByLabelText('Bullet 1 (English)')).toHaveValue('');
  });

  it('says what to set up when there is no AI', async () => {
    server.use(
      http.post('*/api/v1/ai/translate', () =>
        HttpResponse.json(
          { status: 503, title: 'ai_not_configured', code: 'ai_not_configured' },
          { status: 503, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    const { user, form } = await editPosition();

    await user.click(
      within(form).getByRole('button', { name: 'Propose English: Bullet 1 (English)' }),
    );

    expect(await within(form).findByRole('status')).toHaveTextContent(
      'AI is not set up: save your Gemini API key in the desktop app (Settings) to get proposals.',
    );
    expect(within(form).getByLabelText('Bullet 1 (English)')).toHaveValue('');
  });

  it('fills in the missing languages of many entries and saves only the approved proposals', async () => {
    answer((text) => (text.from === 'pl' ? `EN: ${text.text}` : `PL: ${text.text}`));
    const job = api.seedExperience({
      role: 'Developer',
      company: 'Acme',
      bullets: [{ id: null, textPl: 'Napisałem testy', textEn: null }],
    });
    const project = api.seedProject({ name: 'Budget', descriptionEn: 'Splits bills' });
    api.seedProject({ name: 'Done', descriptionPl: 'Gotowe', descriptionEn: 'Done' });
    await renderApp('/profile?section=overview');
    const user = userEvent.setup();

    const panel = await screen.findByRole(
      'region',
      { name: 'Missing languages' },
      { timeout: 10_000 },
    );
    expect(within(panel).getByText(/^2 texts of your positions and projects/)).toBeVisible();
    await user.click(within(panel).getByRole('button', { name: 'Fill in the missing languages' }));

    const bullet = await within(panel).findByLabelText(
      'Proposal in English: Developer — Acme — Bullet 1',
    );
    expect(bullet).toHaveValue('EN: Napisałem testy');
    expect(
      within(panel).getByLabelText('Proposal in Polish: Budget — Description (English)'),
    ).toHaveValue('PL: Splits bills');
    expect(sent('PUT', `/api/v1/profile/experiences/${job.id}`)).toHaveLength(0);

    await user.clear(bullet);
    await user.type(bullet, 'Wrote the tests');
    await user.click(
      within(panel).getByLabelText('Use the proposal: Budget — Description (English)'),
    );
    await user.click(within(panel).getByRole('button', { name: 'Save the chosen (1)' }));

    expect(await screen.findByText('Saved in 1 entries.')).toBeVisible();
    expect(sent('PUT', `/api/v1/profile/projects/${project.id}`)).toHaveLength(0);
    const body = sent('PUT', `/api/v1/profile/experiences/${job.id}`)[0]?.body as {
      bullets: { id: string | null; textPl: string | null; textEn: string | null }[];
    };
    expect(body.bullets).toEqual([
      { id: job.bullets[0]?.id, textPl: 'Napisałem testy', textEn: 'Wrote the tests' },
    ]);
  });
});
