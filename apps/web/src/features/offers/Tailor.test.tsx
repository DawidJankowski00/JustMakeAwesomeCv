import type { Schemas } from '@jmac/api-client';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

const baseContent = {
  settings: { lang: 'pl', template: 'awesome' },
  personal: { fullName: 'Jan Testowy', title: 'Programista' },
  summary: 'Stare podsumowanie.',
  skills: 'Języki: C#, Python',
  experience: [
    { role: 'Developer', company: 'Acme', description: 'System.\n- Punkt A\n- Punkt B' },
    { role: 'Stażysta', company: 'Beta', description: 'Praktyki.' },
  ],
  projects: [],
  certifications: [],
};

const tailoredContent = {
  ...baseContent,
  personal: { fullName: 'Jan Testowy', title: '.NET Developer' },
  summary: 'Programista .NET z doświadczeniem w C#.',
  skills: 'Języki: C#',
  experience: [{ role: 'Developer', company: 'Acme', description: 'System.\n- Punkt B' }],
};

function tailoring(offerId: string, baseCvId: string | null): Schemas['TailoringResponse'] {
  return {
    offerId,
    baseCvId,
    language: 'pl',
    match: {
      score: 57,
      matched: ['C#', 'Docker'],
      missing: ['Rust'],
      niceToHaveMissing: ['Kotlin'],
    },
    selection: {
      title: '.NET Developer',
      summary: 'Programista .NET z doświadczeniem w C#.',
      skillGroups: [],
      experiences: [],
      projects: [],
      certificationIds: [],
      notes: ['Rust jest wymagany, ale nie ma go w profilu.'],
    },
    content: baseCvId ? tailoredContent : { ...tailoredContent, personal: {} },
    warnings: [{ field: 'summary', text: 'Pracował z Kotlin.', technologies: ['Kotlin'] }],
    source: { provider: 'Gemini', model: 'm', promptVersion: 'tailor-cv/v1', cached: false },
  };
}

function first<T>(items: T[]): T {
  const [item] = items;
  if (item === undefined) {
    throw new Error('Nothing found.');
  }

  return item;
}

// Lazy routes load slowly on a cold CI runner.
describe('tailoring a CV to an offer', { timeout: 20_000 }, () => {
  let offers: FakeOffersApi;
  let cvs: FakeCvApi;

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    offers = new FakeOffersApi();
    cvs = new FakeCvApi();
    server.use(...offers.handlers(), ...cvs.handlers());
    fakeAuth();
  });

  const tailorRequests = () =>
    offers.requests.filter((r) => r.method === 'POST' && r.url.pathname.endsWith('/tailor-cv'));

  it('opens from the offer page', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: '.NET Developer', company: 'Acme' });
    const router = await renderApp(`/offers/${offer.id}`);

    await user.click(await screen.findByRole('link', { name: 'Tailor CV' }, { timeout: 10_000 }));

    expect(await screen.findByRole('heading', { name: 'Tailor a CV to this offer' })).toBeVisible();
    expect(router.state.location.pathname).toBe(`/offers/${offer.id}/tailor`);
  });

  it('shows the match, the warnings and the changes, and saves the chosen versions as a new CV', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: '.NET Developer', company: 'Acme' });
    const base = cvs.seed('Main CV', baseContent);
    offers.tailoring = tailoring(offer.id, base.id);
    const router = await renderApp(`/offers/${offer.id}/tailor`);

    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );

    expect(await screen.findByRole('heading', { name: 'Match with the offer: 57%' })).toBeVisible();
    expect(tailorRequests()[0]?.body).toEqual({ baseCvId: null, language: null });
    expect(screen.getByText('Required, not in your profile:').parentElement).toHaveTextContent(
      'Rust',
    );
    expect(
      screen.getByText('"Pracował z Kotlin." names Kotlin, which your profile does not have.'),
    ).toBeVisible();
    expect(screen.getByText('Rust jest wymagany, ale nie ma go w profilu.')).toBeVisible();

    const experience = await screen.findByRole('region', { name: 'Experience' });
    expect(within(experience).getByText('Stażysta — Beta')).toBeVisible();
    expect(within(experience).getByText('left out')).toBeVisible();
    expect(
      within(experience)
        .getByText(/- Punkt A/)
        .closest('del'),
    ).toHaveTextContent('Removed: − - Punkt A');

    // Keep the base summary, take the rest as tailored.
    const summary = screen.getByRole('region', { name: 'Summary' });
    await user.click(within(summary).getByRole('radio', { name: 'Base CV' }));
    const name = screen.getByLabelText('Name of the new CV');
    expect(name).toHaveValue('.NET Developer — Acme');
    await user.click(screen.getByRole('button', { name: 'Save as a new CV' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toMatch(/^\/editor\/cv-/);
    });
    const created = cvs.requests.find((r) => r.method === 'POST' && r.path === '/api/v1/cvs');
    expect(created?.headers.get('Idempotency-Key')).toBeTruthy();
    expect(created?.body).toMatchObject({
      name: '.NET Developer — Acme',
      sourceOfferId: offer.id,
      author: 'Ai',
      isMaster: false,
      content: {
        summary: 'Stare podsumowanie.',
        personal: { fullName: 'Jan Testowy', title: '.NET Developer' },
        experience: tailoredContent.experience,
        skills: 'Języki: C#',
      },
    });
  });

  it('sends the chosen base CV and language', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: 'Developer', company: 'Acme' });
    const base = cvs.seed('English CV', { ...baseContent, settings: { lang: 'en' } });
    offers.tailoring = tailoring(offer.id, base.id);
    await renderApp(`/offers/${offer.id}/tailor`);

    await user.selectOptions(
      await screen.findByLabelText('Base CV', undefined, { timeout: 10_000 }),
      'English CV (EN)',
    );
    await user.selectOptions(screen.getByLabelText('CV language'), 'English');
    await user.click(screen.getByRole('button', { name: 'Propose a tailored CV' }));

    await screen.findByRole('heading', { name: 'Match with the offer: 57%' });
    expect(tailorRequests()[0]?.body).toEqual({ baseCvId: base.id, language: 'en' });
  });

  it('builds a whole new CV without a base CV, with no versions to choose', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: 'Developer', company: 'Acme' });
    offers.tailoring = tailoring(offer.id, null);
    await renderApp(`/offers/${offer.id}/tailor`);

    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );

    expect(await screen.findByText(/There is no base CV yet/)).toBeVisible();
    expect(screen.queryAllByRole('radio')).toHaveLength(0);
    expect(within(screen.getByRole('region', { name: 'Summary' })).getByText('New')).toBeVisible();
  });

  it('announces the proposal and moves the focus to it', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: 'Developer', company: 'Acme' });
    offers.tailoring = tailoring(offer.id, cvs.seed('Main CV', baseContent).id);
    await renderApp(`/offers/${offer.id}/tailor`);

    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );

    const heading = await screen.findByRole('heading', { name: 'Match with the offer: 57%' });
    expect(screen.getByRole('status')).toHaveTextContent('The proposal is ready.');
    await waitFor(() => {
      expect(heading).toHaveFocus();
    });
  });

  it('neither compares nor saves while the base CV cannot be loaded, and loads it again on request', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: 'Developer', company: 'Acme' });
    const base = cvs.seed('Main CV', baseContent);
    offers.tailoring = tailoring(offer.id, base.id);
    let baseFails = true;
    server.use(
      http.get('*/api/v1/cvs/:id', ({ params }) =>
        baseFails && params.id === base.id
          ? HttpResponse.json(
              { status: 404, title: 'cv_not_found', code: 'cv_not_found' },
              { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
            )
          : undefined,
      ),
    );
    await renderApp(`/offers/${offer.id}/tailor`);

    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );

    const changes = await screen.findByRole('region', { name: 'Changes' });
    expect(await within(changes).findByRole('alert')).toHaveTextContent(
      'The base CV could not be loaded',
    );
    expect(screen.queryByText(/There is no base CV yet/)).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Summary' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save as a new CV' })).toBeDisabled();

    baseFails = false;
    await user.click(within(changes).getByRole('button', { name: 'Try again' }));

    const summary = await screen.findByRole('region', { name: 'Summary' });
    expect(within(summary).getByRole('radio', { name: 'Base CV' })).toBeVisible();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save as a new CV' })).toBeEnabled();
  });

  it('replaces the previous proposal while a new one runs and starts its choices again', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: '.NET Developer', company: 'Acme' });
    offers.tailoring = tailoring(offer.id, cvs.seed('Main CV', baseContent).id);
    await renderApp(`/offers/${offer.id}/tailor`);
    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );
    const summary = await screen.findByRole('region', { name: 'Summary' });
    await user.click(within(summary).getByRole('radio', { name: 'Base CV' }));
    await user.clear(screen.getByLabelText('Name of the new CV'));
    await user.type(screen.getByLabelText('Name of the new CV'), 'My name');

    let answer: () => void = () => undefined;
    const held = new Promise<void>((resolve) => {
      answer = resolve;
    });
    server.use(
      http.post('*/api/v1/ai/offers/:offerId/tailor-cv', async () => {
        await held;
        return undefined;
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Propose again' }));

    // While the new proposal runs, the old one (and its save button) is gone.
    expect(await screen.findByText('AI is choosing facts from your profile…')).toBeVisible();
    expect(
      screen.queryByRole('heading', { name: /^Match with the offer/ }),
    ).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Save as a new CV' })).not.toBeInTheDocument();

    answer();
    const again = await screen.findByRole('region', { name: 'Summary' });
    expect(within(again).getByRole('radio', { name: 'Tailored' })).toBeChecked();
    expect(screen.getByLabelText('Name of the new CV')).toHaveValue('.NET Developer — Acme');
  });

  it('keeps the idempotency key when saving again after an error, and uses a new one after a change', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: '.NET Developer', company: 'Acme' });
    offers.tailoring = tailoring(offer.id, cvs.seed('Main CV', baseContent).id);
    const keys: (string | null)[] = [];
    server.use(
      http.post('*/api/v1/cvs', ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'));
        return keys.length < 4
          ? HttpResponse.json(
              { status: 500, title: 'unexpected', code: 'unexpected' },
              { status: 500, headers: { 'Content-Type': 'application/problem+json' } },
            )
          : undefined;
      }),
    );
    const router = await renderApp(`/offers/${offer.id}/tailor`);
    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );
    const saveButton = await screen.findByRole('button', { name: 'Save as a new CV' });
    const saveOnce = async (count: number) => {
      await user.click(saveButton);
      await waitFor(() => {
        expect(keys).toHaveLength(count);
      });
      await waitFor(() => {
        expect(saveButton).toBeEnabled();
      });
    };

    await saveOnce(1);
    await saveOnce(2);
    await user.click(
      within(screen.getByRole('region', { name: 'Summary' })).getByRole('radio', {
        name: 'Base CV',
      }),
    );
    await saveOnce(3);
    await user.type(screen.getByLabelText('Name of the new CV'), ' 2');
    await user.click(saveButton);

    await waitFor(() => {
      expect(router.state.location.pathname).toMatch(/^\/editor\/cv-/);
    });
    expect(keys[0]).toBeTruthy();
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[1]);
    expect(keys[3]).not.toBe(keys[2]);
  });

  function seedDraft(offerId: string, baseCvId: string | null, id: string, createdAt: string) {
    const tailored = tailoring(offerId, baseCvId);
    offers.drafts.set(id, {
      summary: { id, offerId, baseCvId, language: 'pl', source: 'claude-code', createdAt },
      tailoring: {
        ...tailored,
        match: null,
        warnings: [],
        source: {
          provider: 'claude-code',
          model: 'claude-code',
          promptVersion: 'tailor-cv/v1',
          cached: true,
        },
      },
    });
  }

  it("shows Claude's draft from its link and removes it once saved as a CV", async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: '.NET Developer', company: 'Acme' });
    const base = cvs.seed('Main CV', baseContent);
    const draftId = '01234567-89ab-cdef-0123-456789abcdef';
    seedDraft(offer.id, base.id, draftId, '2026-12-02T10:00:00Z');
    const router = await renderApp(`/offers/${offer.id}/tailor?draft=${draftId}`);

    const drafts = await screen.findByRole(
      'region',
      { name: 'CV drafts from Claude' },
      { timeout: 10_000 },
    );
    expect(within(drafts).getByText('Shown below')).toBeVisible();
    const summary = await screen.findByRole('region', { name: 'Summary' });
    expect(within(summary).getByText('Programista .NET z doświadczeniem w C#.')).toBeVisible();
    expect(tailorRequests()).toHaveLength(0);
    expect(screen.getByLabelText('Name of the new CV')).toHaveValue('.NET Developer — Acme');

    await user.click(screen.getByRole('button', { name: 'Save as a new CV' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toMatch(/^\/editor\/cv-/);
    });
    await waitFor(() => {
      expect(offers.drafts.size).toBe(0);
    });
    expect(
      cvs.requests.find((r) => r.method === 'POST' && r.path === '/api/v1/cvs')?.body,
    ).toMatchObject({
      sourceOfferId: offer.id,
      author: 'Ai',
      content: { summary: 'Programista .NET z doświadczeniem w C#.' },
    });
  });

  it("lists Claude's drafts, opens one and discards another", async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: '.NET Developer', company: 'Acme' });
    const base = cvs.seed('Main CV', baseContent);
    seedDraft(offer.id, base.id, '01234567-89ab-cdef-0123-000000000001', '2026-12-01T10:00:00Z');
    seedDraft(offer.id, base.id, '01234567-89ab-cdef-0123-000000000002', '2026-12-02T10:00:00Z');
    await renderApp(`/offers/${offer.id}/tailor`);

    const drafts = await screen.findByRole(
      'region',
      { name: 'CV drafts from Claude' },
      { timeout: 10_000 },
    );
    expect(within(drafts).getAllByRole('listitem')).toHaveLength(2);
    expect(screen.queryByRole('region', { name: 'Summary' })).not.toBeInTheDocument();

    await user.click(first(within(drafts).getAllByRole('button', { name: 'Show' })));
    expect(await screen.findByRole('region', { name: 'Summary' })).toBeVisible();

    await user.click(first(within(drafts).getAllByRole('button', { name: 'Discard' })));
    await waitFor(() => {
      expect(
        within(screen.getByRole('region', { name: 'CV drafts from Claude' })).getAllByRole(
          'listitem',
        ),
      ).toHaveLength(1);
    });
    expect(offers.drafts.has('01234567-89ab-cdef-0123-000000000002')).toBe(false);
    expect(screen.queryByRole('region', { name: 'Summary' })).not.toBeInTheDocument();
  });

  it('says when the offer cannot be loaded instead of offering to tailor', async () => {
    await renderApp('/offers/missing/tailor');

    expect(await screen.findByRole('alert', undefined, { timeout: 10_000 })).toHaveTextContent(
      'This offer no longer exists.',
    );
    expect(screen.queryByRole('button', { name: 'Propose a tailored CV' })).not.toBeInTheDocument();
  });

  it('sends the user to the profile when it is empty', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: 'Developer', company: 'Acme' });
    offers.tailoring = { status: 422, problem: { code: 'profile_empty' } };
    await renderApp(`/offers/${offer.id}/tailor`);

    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('“My skills” is empty');
    expect(within(alert).getByRole('link', { name: 'Fill in My skills' })).toHaveAttribute(
      'href',
      '/profile',
    );
  });

  it('says when AI can be used again after the daily limit', async () => {
    const user = userEvent.setup();
    const offer = offers.seed({ title: 'Developer', company: 'Acme' });
    offers.tailoring = {
      status: 429,
      problem: {
        code: 'ai_quota_exhausted',
        scope: 'provider',
        retryAfter: 3600,
        availableAt: '2026-11-22T08:00:00Z',
      },
    };
    await renderApp(`/offers/${offer.id}/tailor`);

    await user.click(
      await screen.findByRole('button', { name: 'Propose a tailored CV' }, { timeout: 10_000 }),
    );

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /^The shared daily AI limit is used up\. AI is available again on .*2026/,
    );
  });
});
