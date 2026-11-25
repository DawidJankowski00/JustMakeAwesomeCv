import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

// Lazy routes load slowly on a cold CI runner.
describe('offers', { timeout: 20_000 }, () => {
  let api: FakeOffersApi;

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    api = new FakeOffersApi();
    server.use(...api.handlers(), ...new FakeCvApi().handlers());
    fakeAuth();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  const listRequests = () =>
    api.requests.filter((r) => r.method === 'GET' && r.url.pathname === '/api/v1/offers');

  it('lists offers and filters them on the server', async () => {
    const user = userEvent.setup();
    api.seed({
      title: '.NET Developer',
      company: 'Acme',
      salaryMin: 12000,
      salaryMax: 18000,
      salaryCurrency: 'PLN',
      salaryPeriod: 'Month',
    });
    api.seed({
      title: 'Frontend Developer',
      company: 'Globex',
      stage: 'TechnicalInterview',
      workMode: 'Remote',
    });
    await renderApp('/offers');

    const table = await screen.findByRole('table', undefined, { timeout: 10_000 });
    expect(within(table).getAllByRole('row')).toHaveLength(3);
    expect(within(table).getByText('12,000–18,000 PLN per month')).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Stage'), 'In progress');
    await waitFor(() => {
      expect(within(screen.getByRole('table')).getAllByRole('row')).toHaveLength(2);
    });
    expect(listRequests().at(-1)?.url.searchParams.get('inProgress')).toBe('true');

    await user.selectOptions(screen.getByLabelText('Work mode'), 'Remote');
    await user.type(screen.getByLabelText('Search offers'), 'front');
    await waitFor(() => {
      const query = listRequests().at(-1)?.url.searchParams;
      expect(query?.get('workMode')).toBe('Remote');
      expect(query?.get('q')).toBe('front');
    });
    expect(screen.getByRole('link', { name: 'Frontend Developer' })).toBeInTheDocument();
  });

  it('changes the stage from the table at once and keeps it after the API confirms', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Backend', company: 'Acme' });
    await renderApp('/offers');

    const select = await screen.findByLabelText('Stage of Backend', undefined, { timeout: 10_000 });
    await user.selectOptions(select, 'HR contact');

    expect(select).toHaveValue('HrContact');
    expect(await screen.findByText('"Backend" moved to HR contact.')).toBeInTheDocument();
    expect(api.offers.get(offer.id)?.offer.stage).toBe('HrContact');
  });

  it('restores the previous stage when the API refuses the change', async () => {
    const user = userEvent.setup();
    api.seed({ title: 'Backend', company: 'Acme' });
    api.failStageChanges = 500;
    await renderApp('/offers');

    const select = await screen.findByLabelText('Stage of Backend', undefined, { timeout: 10_000 });
    await user.selectOptions(select, 'Job offer');

    expect(await screen.findByText('Something went wrong. Try again.')).toBeInTheDocument();
    await waitFor(() => {
      expect(select).toHaveValue('Applied');
    });
  });

  it('warns about a duplicate while typing and creates a new offer', async () => {
    const user = userEvent.setup();
    const existing = api.seed({
      title: 'Java Developer',
      company: 'Initech',
      sourceUrl: 'https://example.com/jobs/1',
    });
    await renderApp('/offers/new');

    const url = await screen.findByLabelText('Offer link', undefined, { timeout: 10_000 });
    await user.type(url, 'https://example.com/jobs/1');
    const warning = await screen.findByRole('status', { name: 'Possible duplicates' });
    expect(within(warning).getByRole('link', { name: 'Java Developer — Initech' })).toHaveAttribute(
      'href',
      `/offers/${existing.id}`,
    );

    await user.clear(url);
    await user.type(url, 'https://example.com/jobs/2');
    await user.type(screen.getByLabelText(/Position/), 'Kotlin Developer');
    await user.type(screen.getByLabelText(/Company/), 'Hooli');
    await user.selectOptions(screen.getByLabelText('Work mode'), 'Hybrid');
    await user.type(screen.getByLabelText('Salary from'), '15 000');
    await user.click(screen.getByRole('button', { name: 'Add offer' }));

    expect(await screen.findByRole('heading', { name: 'Kotlin Developer' })).toBeInTheDocument();
    const created = api.requests.find(
      (r) => r.method === 'POST' && r.url.pathname === '/api/v1/offers',
    );
    expect(created?.body).toMatchObject({
      url: 'https://example.com/jobs/2',
      title: 'Kotlin Developer',
      company: 'Hooli',
      workMode: 'Hybrid',
      salaryMin: 15000,
      salaryCurrency: 'PLN',
      stage: 'Applied',
    });
    expect(created?.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('requires a position and a company', async () => {
    const user = userEvent.setup();
    await renderApp('/offers/new');

    await user.click(await screen.findByRole('button', { name: 'Add offer' }, { timeout: 10_000 }));

    expect(screen.getByRole('alert')).toHaveTextContent('Position and company are required.');
    expect(api.requests.some((r) => r.method === 'POST')).toBe(false);
  });

  it('starts a new offer from a link pasted on the offer list', async () => {
    await renderApp('/offers');
    await screen.findByText('No offers yet. Add the first one.', undefined, { timeout: 10_000 });

    fireEvent.paste(document.body, {
      clipboardData: { getData: () => 'https://justjoin.it/job-offer/acme-dev' },
    });

    expect(await screen.findByLabelText('Offer link', undefined, { timeout: 10_000 })).toHaveValue(
      'https://justjoin.it/job-offer/acme-dev',
    );
  });

  it('edits an offer with If-Match and explains a conflict', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    const etag = api.etag(offer.id);
    await renderApp(`/offers/${offer.id}`);

    const notes = await screen.findByRole('textbox', { name: 'Notes' }, { timeout: 10_000 });
    await user.type(notes, 'Ask about the team');
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByText('Offer saved.')).toBeInTheDocument();
    const put = api.requests.find((r) => r.method === 'PUT');
    expect(put?.headers.get('If-Match')).toBe(etag);
    expect(put?.body).toMatchObject({ notes: 'Ask about the team', title: 'Data Engineer' });

    api.changeElsewhere(offer.id, { title: 'Senior Data Engineer' });
    await user.type(notes, '!');
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('This offer was changed elsewhere.');
  });

  it('changes the stage with a note and shows it in the timeline', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const stage = await screen.findByRole('combobox', { name: 'Stage' }, { timeout: 10_000 });
    await screen.findByRole('option', { name: 'Technical interview' });
    await user.selectOptions(stage, 'Technical interview');
    await user.type(screen.getByLabelText('Note (optional)'), 'With the CTO');
    await user.click(screen.getByRole('button', { name: 'Change stage' }));

    const timeline = screen.getByRole('region', { name: 'Timeline' });
    expect(await within(timeline).findByText('Applied → Technical interview')).toBeInTheDocument();
    expect(within(timeline).getByText('With the CTO')).toBeInTheDocument();
  });

  it('deletes an offer and returns to the list', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'To remove', company: 'Acme' });
    await renderApp(`/offers/${offer.id}`);

    await user.click(
      await screen.findByRole('button', { name: 'Delete offer' }, { timeout: 10_000 }),
    );

    expect(await screen.findByText('No offers yet. Add the first one.')).toBeInTheDocument();
    expect(api.offers.size).toBe(0);
  });

  it('uploads a file straight to storage and confirms it', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const input = await screen.findByLabelText('Add files to Recruitment tasks', undefined, {
      timeout: 10_000,
    });
    await user.upload(input, new File(['%PDF-1.7 task'], 'task.pdf', { type: 'application/pdf' }));

    expect(await screen.findByText('task.pdf uploaded.')).toBeInTheDocument();
    const folder = screen.getByRole('region', { name: 'Recruitment tasks' });
    expect(within(folder).getByText('task.pdf')).toBeInTheDocument();
    const ticket = api.requests.find((r) => r.url.pathname.endsWith('/files/upload-url'));
    expect(ticket?.body).toMatchObject({
      folderId: offer.folders[1]?.id,
      fileName: 'task.pdf',
      sizeBytes: 13,
      sha256: expect.stringMatching(/^[0-9a-f]{64}$/) as unknown,
    });
    const uploaded = api.requests.find((r) => r.url.host === 'storage.test');
    expect(uploaded?.headers.get('Content-Type')).toBe('application/pdf');
    expect(uploaded?.headers.has('Authorization')).toBe(false);
    expect(api.requests.some((r) => r.url.pathname.endsWith('/confirm'))).toBe(true);

    await user.click(within(folder).getByRole('button', { name: 'Delete: task.pdf' }));
    expect(await screen.findByText('task.pdf deleted.')).toBeInTheDocument();
  });

  it('refuses file types the API does not accept before uploading', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const input = await screen.findByLabelText('Add files to CV', undefined, { timeout: 10_000 });
    await user.upload(input, new File(['MZ'], 'setup.exe'));

    expect(
      await screen.findByText(
        'setup.exe: allowed are PDF, DOCX, ZIP, PNG, JPG, TXT, MD and EML files.',
      ),
    ).toBeInTheDocument();
    expect(api.requests.some((r) => r.url.pathname.endsWith('/upload-url'))).toBe(false);
  });

  it('shows the board with a column per stage', async () => {
    api.seed({ title: 'One', company: 'A' });
    api.seed({ title: 'Two', company: 'B', stage: 'TechnicalInterview' });
    await renderApp('/offers/board');

    const interview = await screen.findByRole(
      'region',
      { name: 'Technical interview' },
      { timeout: 10_000 },
    );
    expect(within(interview).getByRole('link', { name: 'Two' })).toBeInTheDocument();
    expect(
      within(screen.getByRole('region', { name: 'Saved' })).getByText('No offers'),
    ).toBeInTheDocument();
    expect(screen.getAllByRole('region')).toHaveLength(9);
  });

  it('shows the statistics', async () => {
    api.seed({ title: 'One', company: 'A' });
    api.seed({ title: 'Two', company: 'B', stage: 'HrContact' });
    await renderApp('/stats');

    expect(
      await screen.findByRole('heading', { name: 'Statistics' }, { timeout: 10_000 }),
    ).toBeInTheDocument();
    expect(await screen.findByText('50%')).toBeInTheDocument();
    const funnel = screen.getByRole('region', { name: 'Recruitment funnel' });
    expect(within(funnel).getByRole('rowheader', { name: 'Applied' })).toBeInTheDocument();
    expect(
      within(screen.getByRole('region', { name: 'Average time in stage' })).getByText('4.5 days'),
    ).toBeInTheDocument();
  });

  it('saves the salary period and currency shown in the form of an offer without a salary', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'No salary yet', company: 'Acme' });
    await renderApp(`/offers/${offer.id}`);

    const period = await screen.findByLabelText('Period', undefined, { timeout: 10_000 });
    expect(period).toHaveValue('Month');
    expect(screen.getByLabelText('Currency')).toHaveValue('PLN');
    await user.type(screen.getByLabelText('Salary from'), '15000');
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    await screen.findByText('Offer saved.');
    expect(api.requests.find((r) => r.method === 'PUT')?.body).toMatchObject({
      salaryMin: 15000,
      salaryCurrency: 'PLN',
      salaryPeriod: 'Month',
    });
  });

  it('resends the same offer with the same idempotency key after a lost response', async () => {
    const user = userEvent.setup();
    const keys: (string | null)[] = [];
    let first = true;
    server.use(
      http.post('*/api/v1/offers', ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'));
        if (first) {
          first = false;
          return HttpResponse.error();
        }

        return undefined;
      }),
    );
    await renderApp('/offers/new');
    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Go Developer',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');

    await user.click(screen.getByRole('button', { name: 'Add offer' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
    await user.click(screen.getByRole('button', { name: 'Add offer' }));

    expect(await screen.findByRole('heading', { name: 'Go Developer' })).toBeInTheDocument();
    expect(keys).toHaveLength(2);
    expect(keys[1]).toBe(keys[0]);
  });

  it('uses a new idempotency key once the form changed', async () => {
    const user = userEvent.setup();
    const keys: (string | null)[] = [];
    server.use(
      http.post('*/api/v1/offers', ({ request }) => {
        keys.push(request.headers.get('Idempotency-Key'));
        return HttpResponse.error();
      }),
    );
    await renderApp('/offers/new');
    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Go Developer',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');

    await user.click(screen.getByRole('button', { name: 'Add offer' }));
    await screen.findByRole('alert');
    await user.type(screen.getByLabelText(/Company/), ' Inc');
    await user.click(screen.getByRole('button', { name: 'Add offer' }));

    await waitFor(() => {
      expect(keys).toHaveLength(2);
    });
    expect(keys[1]).not.toBe(keys[0]);
  });

  it('reports a failed deletion', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Stays', company: 'Acme' });
    server.use(
      http.delete('*/api/v1/offers/:id', () =>
        HttpResponse.json({ code: 'offer_not_found' }, { status: 404 }),
      ),
    );
    await renderApp(`/offers/${offer.id}`);

    await user.click(
      await screen.findByRole('button', { name: 'Delete offer' }, { timeout: 10_000 }),
    );

    expect(await screen.findByRole('alert')).toHaveTextContent('This offer no longer exists.');
    expect(screen.getByRole('heading', { name: 'Stays' })).toBeInTheDocument();
  });

  it('rolls back only the refused stage change when two changes overlap', async () => {
    const user = userEvent.setup();
    const refused = api.seed({ title: 'Refused', company: 'A' });
    api.seed({ title: 'Accepted', company: 'B' });
    api.failStageFor.set(refused.id, 500);
    // The refused change answers only after the other one has been saved.
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    server.use(
      http.post(`*/api/v1/offers/${refused.id}/stage`, async () => {
        await gate;
        return undefined;
      }),
    );
    await renderApp('/offers');

    const refusedSelect = await screen.findByLabelText('Stage of Refused', undefined, {
      timeout: 10_000,
    });
    const acceptedSelect = screen.getByLabelText('Stage of Accepted');
    await user.selectOptions(refusedSelect, 'Job offer');
    await user.selectOptions(acceptedSelect, 'Final stage');
    expect(await screen.findByText('"Accepted" moved to Final stage.')).toBeInTheDocument();
    // Hold reloads of the list, so what is seen is the rollback itself, not fresh server data.
    let releaseLists: () => void = () => undefined;
    const lists = new Promise<void>((resolve) => {
      releaseLists = resolve;
    });
    server.use(
      http.get('*/api/v1/offers', async () => {
        await lists;
        return undefined;
      }),
    );
    release();

    expect(await screen.findByText('Something went wrong. Try again.')).toBeInTheDocument();
    expect(refusedSelect).toHaveValue('Applied');
    expect(acceptedSelect).toHaveValue('FinalStage');
    releaseLists();
  });

  describe('filling in a new offer with AI', () => {
    const offerText =
      'Senior .NET Developer\nAcme Sp. z o.o.\nWarszawa, hybrid\n18 000 – 24 000 EUR';
    const extraction = {
      title: '.NET Developer',
      company: 'Acme',
      location: 'Warszawa',
      workMode: 'Hybrid' as const,
      seniority: 'Senior',
      contractTypes: 'B2B, UoP',
      salaryMin: 18000,
      salaryMax: 24000,
      salaryCurrency: 'EUR',
      salaryPeriod: 'Month' as const,
      salaryIsGross: false,
      requiredSkills: [
        { name: 'C#', skillId: 'skill-1', catalogName: 'C#' },
        { name: 'k8s', skillId: 'skill-2', catalogName: 'Kubernetes' },
      ],
      niceToHaveSkills: [{ name: 'InternalTool', skillId: null, catalogName: null }],
      responsibilities: ['Build APIs'],
      language: 'pl',
      source: { provider: 'Gemini', model: 'm', promptVersion: 'extract-offer/v1', cached: false },
    };

    it('fills the empty fields from the pasted text and keeps what the user typed', async () => {
      const user = userEvent.setup();
      api.extraction = extraction;
      await renderApp('/offers/new');

      const url = await screen.findByLabelText('Offer link', undefined, { timeout: 10_000 });
      await user.type(url, 'https://example.com/jobs/9');
      await user.type(screen.getByLabelText(/Company/), 'My Company');
      await user.click(screen.getByLabelText('Offer text'));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in the form' }));

      expect(
        await screen.findByText('Filled in 8 fields from the offer. Check them before saving.'),
      ).toBeInTheDocument();
      expect(screen.getByLabelText(/Position/)).toHaveValue('.NET Developer');
      expect(screen.getByLabelText(/Company/)).toHaveValue('My Company');
      expect(screen.getByLabelText('Location')).toHaveValue('Warszawa');
      expect(screen.getByLabelText('Work mode')).toHaveValue('Hybrid');
      expect(screen.getByLabelText('Contract type')).toHaveValue('B2B, UoP');
      expect(screen.getByLabelText('Salary from')).toHaveValue('18000');
      expect(screen.getByLabelText('Salary to')).toHaveValue('24000');
      expect(screen.getByLabelText('Currency')).toHaveValue('EUR');
      expect(screen.getByLabelText('Description')).toHaveValue(offerText);
      expect(
        screen.getByText('Skills in the offer: C#, Kubernetes, InternalTool'),
      ).toBeInTheDocument();

      const sent = api.requests.find((r) => r.url.pathname === '/api/v1/ai/extract-offer');
      expect(sent?.body).toEqual({ text: offerText, url: 'https://example.com/jobs/9' });
    });

    it('says when AI can be used again after the daily limit', async () => {
      const user = userEvent.setup();
      api.extraction = {
        status: 429,
        problem: {
          code: 'ai_quota_exhausted',
          scope: 'user',
          retryAfter: 3600,
          availableAt: '2026-11-21T08:00:00Z',
        },
      };
      await renderApp('/offers/new');

      await user.click(await screen.findByLabelText('Offer text', undefined, { timeout: 10_000 }));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in the form' }));

      expect(
        await screen.findByText(
          /^Your daily AI limit is used up\. AI is available again on .*2026/,
        ),
      ).toBeInTheDocument();
      expect(screen.getByLabelText(/Position/)).toHaveValue('');
    });

    it('keeps what the user types while the AI is still reading the offer', async () => {
      const user = userEvent.setup();
      api.extraction = extraction;
      let release: () => void = () => undefined;
      api.extractionHold = new Promise<void>((resolve) => {
        release = resolve;
      });
      await renderApp('/offers/new');

      await user.click(await screen.findByLabelText('Offer text', undefined, { timeout: 10_000 }));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in the form' }));
      expect(await screen.findByRole('button', { name: 'Reading the offer…' })).toBeDisabled();
      await user.type(screen.getByLabelText('Location'), 'Gdańsk');
      release();

      expect(await screen.findByText(/^Filled in [0-9]+ fields/)).toBeInTheDocument();
      expect(screen.getByLabelText('Location')).toHaveValue('Gdańsk');
      expect(screen.getByLabelText(/Position/)).toHaveValue('.NET Developer');
    });

    it('says in how many seconds to try again after too many requests', async () => {
      const user = userEvent.setup();
      api.extraction = { status: 429, problem: { code: 'rate_limited', retryAfter: 5 } };
      await renderApp('/offers/new');

      await user.click(await screen.findByLabelText('Offer text', undefined, { timeout: 10_000 }));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in the form' }));

      expect(
        await screen.findByText('Too many AI requests. Try again in 5 s.'),
      ).toBeInTheDocument();
    });

    it('asks for the text before calling the AI', async () => {
      const user = userEvent.setup();
      await renderApp('/offers/new');

      await user.click(
        await screen.findByRole('button', { name: 'Fill in the form' }, { timeout: 10_000 }),
      );

      expect(screen.getByText('Paste the offer text first.')).toBeInTheDocument();
      expect(api.requests.some((r) => r.url.pathname === '/api/v1/ai/extract-offer')).toBe(false);
    });
  });
});
