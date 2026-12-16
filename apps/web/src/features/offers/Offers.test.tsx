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

    expect(screen.queryByRole('combobox', { name: 'Stage' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Filters' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Stage' }), 'In progress');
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

    // The folded filters say how many there are, and go away together; the search stays.
    await user.click(screen.getByRole('button', { name: 'Filters (2)' }));
    expect(screen.queryByRole('combobox', { name: 'Stage' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Filters' })).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: 'Clear filters' })).not.toBeInTheDocument();
    });
    await user.type(screen.getByLabelText('Search offers'), 'end');
    await waitFor(() => {
      const query = listRequests().at(-1)?.url.searchParams;
      expect(query?.get('q')).toBe('frontend');
      expect(query?.has('inProgress')).toBe(false);
      expect(query?.has('workMode')).toBe(false);
    });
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
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await user.selectOptions(screen.getByLabelText('Work mode'), 'Hybrid');
    await user.type(screen.getByLabelText('Salary from'), '15 000');
    await user.click(screen.getByRole('button', { name: 'Save offer' }));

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

    await user.click(
      await screen.findByRole('button', { name: 'Save offer' }, { timeout: 10_000 }),
    );

    expect(screen.getByRole('alert')).toHaveTextContent('Position and company are required.');
    expect(api.requests.some((r) => r.method === 'POST')).toBe(false);
  });

  it('asks for the link, the position and the company; the rest is folded and counted', async () => {
    const user = userEvent.setup();
    const router = await renderApp('/offers/new');
    const link = await screen.findByRole('textbox', { name: 'Offer link' }, { timeout: 10_000 });
    expect(link).toBeVisible();
    expect(screen.getAllByRole('textbox').map((box) => box.getAttribute('name'))).toEqual([
      'url',
      'title',
      'company',
    ]);
    // The header has a list of its own: the language.
    expect(within(screen.getByRole('main')).queryByRole('combobox')).not.toBeInTheDocument();

    const details = screen.getByRole('button', { name: 'More details' });
    expect(details).toHaveAttribute('aria-expanded', 'false');
    await user.click(details);
    await user.type(screen.getByRole('textbox', { name: 'Location' }), 'Gdańsk');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Work mode' }), 'Remote');
    await user.type(screen.getByRole('textbox', { name: 'Notes' }), '   ');
    await user.click(screen.getByRole('button', { name: 'More details (2 filled in)' }));
    expect(screen.queryByRole('textbox', { name: 'Location' })).not.toBeInTheDocument();

    // Folded or open: the next new offer starts the same way.
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await router.navigate({ to: '/offers' });
    await screen.findByRole('heading', { name: 'Job offers' });
    await router.navigate({ to: '/offers/new' });
    expect(await screen.findByRole('button', { name: 'More details' })).toHaveAttribute(
      'aria-expanded',
      'true',
    );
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

    await user.click(await screen.findByRole('button', { name: 'Edit' }, { timeout: 10_000 }));
    await user.type(screen.getByRole('textbox', { name: 'Notes' }), 'Ask about the team');
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByText('Offer saved.')).toBeInTheDocument();
    const put = api.requests.find((r) => r.method === 'PUT');
    expect(put?.headers.get('If-Match')).toBe(etag);
    expect(put?.body).toMatchObject({ notes: 'Ask about the team', title: 'Data Engineer' });

    api.changeElsewhere(offer.id, { title: 'Senior Data Engineer' });
    expect(screen.getByText('Ask about the team')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    await user.type(screen.getByRole('textbox', { name: 'Notes' }), '!');
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('This offer was changed elsewhere.');
  });

  it('changes the stage with a note and shows it in the timeline', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const stage = await screen.findByRole('combobox', { name: 'Stage' }, { timeout: 10_000 });
    await screen.findByRole('option', { name: 'Technical interview' });
    await user.click(screen.getByRole('button', { name: 'Add a note' }));
    await user.selectOptions(stage, 'Technical interview');
    await user.type(screen.getByLabelText('Note (optional)'), 'With the CTO');
    expect(api.offers.get(offer.id)?.offer.stage).toBe('Applied');
    await user.click(screen.getByRole('button', { name: 'Change stage' }));

    await user.click(screen.getByRole('button', { name: /^Timeline/ }));
    const timeline = screen.getByRole('region', { name: 'Timeline' });
    expect(await within(timeline).findByText('Applied → Technical interview')).toBeInTheDocument();
    expect(within(timeline).getByText('With the CTO')).toBeInTheDocument();
  });

  it('changes the stage at once when it is chosen', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const stage = await screen.findByRole('combobox', { name: 'Stage' }, { timeout: 10_000 });
    await screen.findByRole('option', { name: 'HR contact' });
    await user.selectOptions(stage, 'HR contact');

    expect(await screen.findByText('"Data Engineer" moved to HR contact.')).toBeInTheDocument();
    expect(api.offers.get(offer.id)?.offer.stage).toBe('HrContact');
    expect(screen.queryByRole('button', { name: 'Change stage' })).not.toBeInTheDocument();
  });

  it('a stage chosen on the keyboard waits for the button', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const stage = await screen.findByRole('combobox', { name: 'Stage' }, { timeout: 10_000 });
    await screen.findByRole('option', { name: 'HR contact' });
    stage.focus();
    await user.keyboard('{ArrowDown}');
    fireEvent.change(stage, { target: { value: 'HrContact' } });

    expect(api.requests.some((r) => r.url.pathname.endsWith('/stage'))).toBe(false);
    await user.click(screen.getByRole('button', { name: 'Change stage' }));
    expect(await screen.findByText('"Data Engineer" moved to HR contact.')).toBeInTheDocument();
  });

  it('shows the facts to read, and the fields only after Edit', async () => {
    const user = userEvent.setup();
    const offer = api.seed({
      title: 'Data Engineer',
      company: 'Umbrella',
      seniority: 'Senior',
      notes: 'Ask about the team',
      descriptionText: `We build things. ${'x'.repeat(1000)} The last sentence.`,
    });
    await renderApp(`/offers/${offer.id}`);

    const details = within(
      await screen.findByRole('region', { name: 'Details' }, { timeout: 10_000 }),
    );
    expect(details.getByText('Senior')).toBeInTheDocument();
    expect(details.getByText('Ask about the team')).toBeInTheDocument();
    expect(details.queryByText(/The last sentence/)).not.toBeInTheDocument();
    await user.click(details.getByRole('button', { name: 'Show the whole description' }));
    expect(details.getByText(/The last sentence/)).toBeInTheDocument();
    expect(details.queryByRole('textbox')).not.toBeInTheDocument();

    await user.click(details.getByRole('button', { name: 'Edit' }));
    expect(details.getByLabelText('Offer link')).toHaveFocus();
    expect(details.getByRole('textbox', { name: 'Notes' })).toHaveValue('Ask about the team');
    await user.click(details.getByRole('button', { name: 'Cancel' }));
    expect(details.getByRole('button', { name: 'Edit' })).toHaveFocus();
  });

  it('asks before unsaved changes of the details are lost', async () => {
    const user = userEvent.setup();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    const router = await renderApp(`/offers/${offer.id}`);
    await user.click(await screen.findByRole('button', { name: 'Edit' }, { timeout: 10_000 }));

    await user.type(screen.getByRole('textbox', { name: 'Notes' }), 'Draft');
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(confirm).toHaveBeenCalledTimes(1);
    await user.click(screen.getByRole('link', { name: /All offers/ }));
    await waitFor(() => {
      expect(confirm).toHaveBeenCalledTimes(2);
    });
    expect(router.state.location.pathname).toBe(`/offers/${offer.id}`);
    expect(screen.getByRole('textbox', { name: 'Notes' })).toHaveValue('Draft');

    confirm.mockReturnValue(true);
    await user.click(screen.getByRole('link', { name: /All offers/ }));
    expect(await screen.findByRole('heading', { name: 'Job offers' })).toBeInTheDocument();
    expect(api.requests.some((r) => r.method === 'PUT')).toBe(false);
  });

  it('shows the reminder that comes first and marks it as done', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    api.remind(offer.id, 'Thank the recruiter', '2099-02-01T10:00:00Z');
    api.remind(offer.id, 'Call back', '2020-01-01T10:00:00Z');
    await renderApp(`/offers/${offer.id}`);

    const next = within(
      await screen.findByRole('region', { name: 'Next step' }, { timeout: 10_000 }),
    );
    expect(await next.findByText('Call back')).toBeInTheDocument();
    expect(next.getByText(/2020.*, overdue$/)).toBeInTheDocument();
    await user.click(next.getByRole('button', { name: 'Mark as done' }));

    expect(await next.findByText('Thank the recruiter')).toBeInTheDocument();
    expect(next.queryByText(/overdue/)).not.toBeInTheDocument();
  });

  it('keeps files and history folded, and remembers what was opened', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    const other = api.seed({ title: 'Tester', company: 'Hooli' });
    const router = await renderApp(`/offers/${offer.id}`);

    const files = await screen.findByRole('button', { name: /^Files/ }, { timeout: 10_000 });
    expect(files).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('region', { name: 'Recruitment tasks' })).not.toBeInTheDocument();
    await user.click(files);
    expect(screen.getByRole('region', { name: 'Recruitment tasks' })).toBeInTheDocument();

    await router.navigate({ to: '/offers/$offerId', params: { offerId: other.id } });
    await screen.findByRole('heading', { name: 'Tester' });
    expect(screen.getByRole('button', { name: /^Files/ })).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('button', { name: /^Timeline/ })).toHaveAttribute(
      'aria-expanded',
      'false',
    );
  });

  it('deletes an offer and returns to the list', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'To remove', company: 'Acme' });
    await renderApp(`/offers/${offer.id}`);

    await user.click(await screen.findByRole('button', { name: 'More' }, { timeout: 10_000 }));
    await user.click(screen.getByRole('menuitem', { name: 'Delete offer' }));

    expect(await screen.findByText('No offers yet. Add the first one.')).toBeInTheDocument();
    expect(api.offers.size).toBe(0);
  });

  it('uploads a file straight to storage and confirms it', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    await user.click(await screen.findByRole('button', { name: /^Files/ }, { timeout: 10_000 }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Folder' }), 'Recruitment tasks');
    const input = screen.getByLabelText('Add files to Recruitment tasks');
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

  it('drops a file on a folder, also an empty one', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    await user.click(await screen.findByRole('button', { name: /^Files/ }, { timeout: 10_000 }));
    const folder = screen.getByRole('region', { name: 'Correspondence' });
    expect(within(folder).getByText('No files')).toBeInTheDocument();
    expect(within(folder).queryByRole('button')).not.toBeInTheDocument();
    fireEvent.drop(folder, {
      dataTransfer: { files: [new File(['hello'], 'mail.txt', { type: 'text/plain' })] },
    });

    expect(await within(folder).findByText('mail.txt')).toBeInTheDocument();
    const ticket = api.requests.find((r) => r.url.pathname.endsWith('/files/upload-url'));
    expect(ticket?.body).toMatchObject({ folderId: offer.folders[2]?.id, fileName: 'mail.txt' });
  });

  it('makes a new folder from More and chooses it for the next files', async () => {
    const user = userEvent.setup();
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    await user.click(await screen.findByRole('button', { name: /^Files/ }, { timeout: 10_000 }));
    expect(screen.queryByLabelText('Folder name')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'More: files' }));
    await user.click(screen.getByRole('menuitem', { name: 'New folder' }));
    expect(screen.getByLabelText('Folder name')).toHaveFocus();
    await user.keyboard('Contracts{Enter}');

    expect(await screen.findByText('Folder "Contracts" created.')).toBeInTheDocument();
    expect(screen.queryByLabelText('Folder name')).not.toBeInTheDocument();
    const folder = screen.getByRole('combobox', { name: 'Folder' });
    expect(folder).toHaveDisplayValue('Contracts');
    expect(folder).toHaveFocus();
    expect(screen.getByLabelText('Add files to Contracts')).toBeInTheDocument();
  });

  it('refuses file types the API does not accept before uploading', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    await user.click(await screen.findByRole('button', { name: /^Files/ }, { timeout: 10_000 }));
    const input = screen.getByLabelText('Add files to CV');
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

    await user.click(await screen.findByRole('button', { name: 'Edit' }, { timeout: 10_000 }));
    const period = screen.getByLabelText('Period');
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

    await user.click(screen.getByRole('button', { name: 'Save offer' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Cannot reach the server');
    await user.click(screen.getByRole('button', { name: 'Save offer' }));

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

    await user.click(screen.getByRole('button', { name: 'Save offer' }));
    await screen.findByRole('alert');
    await user.type(screen.getByLabelText(/Company/), ' Inc');
    await user.click(screen.getByRole('button', { name: 'Save offer' }));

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

    await user.click(await screen.findByRole('button', { name: 'More' }, { timeout: 10_000 }));
    await user.click(screen.getByRole('menuitem', { name: 'Delete offer' }));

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
    /** The text is asked for only when the user wants it. */
    const openText = async (user: ReturnType<typeof userEvent.setup>) => {
      await user.click(
        await screen.findByRole(
          'button',
          { name: 'Fill in from the offer text' },
          { timeout: 10_000 },
        ),
      );
    };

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
      await openText(user);

      const url = await screen.findByLabelText('Offer link', undefined, { timeout: 10_000 });
      await user.type(url, 'https://example.com/jobs/9');
      await user.type(screen.getByLabelText(/Company/), 'My Company');
      await user.click(screen.getByLabelText('Offer text'));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in' }));

      expect(
        await screen.findByText('Filled in 8 fields from the offer. Check them before saving.'),
      ).toBeInTheDocument();
      // The filled in fields are on the screen, though the user never opened them.
      expect(screen.getByRole('button', { name: 'More details (7 filled in)' })).toHaveAttribute(
        'aria-expanded',
        'true',
      );
      expect(screen.getByRole('textbox', { name: 'Location' })).toBeVisible();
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
      await openText(user);

      await user.click(await screen.findByLabelText('Offer text', undefined, { timeout: 10_000 }));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in' }));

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
      await openText(user);

      await user.click(await screen.findByLabelText('Offer text', undefined, { timeout: 10_000 }));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in' }));
      expect(await screen.findByRole('button', { name: 'Reading the offer…' })).toBeDisabled();
      await user.click(screen.getByRole('button', { name: 'More details' }));
      await user.type(screen.getByRole('textbox', { name: 'Location' }), 'Gdańsk');
      release();

      expect(await screen.findByText(/^Filled in [0-9]+ fields/)).toBeInTheDocument();
      expect(screen.getByLabelText('Location')).toHaveValue('Gdańsk');
      expect(screen.getByLabelText(/Position/)).toHaveValue('.NET Developer');
    });

    it('says in how many seconds to try again after too many requests', async () => {
      const user = userEvent.setup();
      api.extraction = { status: 429, problem: { code: 'rate_limited', retryAfter: 5 } };
      await renderApp('/offers/new');
      await openText(user);

      await user.click(await screen.findByLabelText('Offer text', undefined, { timeout: 10_000 }));
      await user.paste(offerText);
      await user.click(screen.getByRole('button', { name: 'Fill in' }));

      expect(
        await screen.findByText('Too many AI requests. Try again in 5 s.'),
      ).toBeInTheDocument();
    });

    it('asks for the text before calling the AI', async () => {
      const user = userEvent.setup();
      await renderApp('/offers/new');
      await openText(user);

      await user.click(await screen.findByRole('button', { name: 'Fill in' }, { timeout: 10_000 }));

      expect(screen.getByText('Paste the offer text first.')).toBeInTheDocument();
      expect(api.requests.some((r) => r.url.pathname === '/api/v1/ai/extract-offer')).toBe(false);
    });
  });
});
