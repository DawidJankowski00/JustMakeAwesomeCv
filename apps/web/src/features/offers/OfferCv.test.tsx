import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import type { CvSummary } from './api';
import { orderCvChoices } from './cvChoice';

const content = (lang: 'pl' | 'en') => ({ settings: { lang } });

describe('the order of the CVs to choose from', () => {
  const cv = (id: string, fields: Partial<CvSummary> = {}): CvSummary => ({
    id,
    name: id,
    language: 'en',
    templateId: 'awesome',
    isMaster: false,
    currentVersionNo: 1,
    sourceOfferId: null,
    updatedAt: '2026-11-01T10:00:00Z',
    generatedByAi: false,
    createdAt: '2026-11-01T10:00:00Z',
    ...fields,
  });
  const ids = (cvs: CvSummary[]) => cvs.map((c) => c.id);

  it('puts the CVs made for the offer first, then the main CV in its language', () => {
    const cvs = [
      cv('main-en', { isMaster: true }),
      cv('main-pl', { isMaster: true, language: 'pl' }),
      cv('other'),
      cv('tailored', { sourceOfferId: 'offer-1' }),
      cv('for-another', { sourceOfferId: 'offer-2' }),
    ];

    expect(ids(orderCvChoices(cvs, { id: 'offer-1', cvLanguage: 'pl' }))).toEqual([
      'tailored',
      'main-pl',
      'main-en',
      'other',
      'for-another',
    ]);
  });

  it('keeps the order of the list without an offer and a language', () => {
    const cvs = [cv('b', { sourceOfferId: null }), cv('a', { isMaster: true })];

    expect(ids(orderCvChoices(cvs, {}))).toEqual(['b', 'a']);
  });
});

// Lazy routes load slowly on a cold CI runner.
describe('the CV of an offer', { timeout: 20_000 }, () => {
  let api: FakeOffersApi;
  let cvs: FakeCvApi;

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    api = new FakeOffersApi();
    cvs = new FakeCvApi();
    server.use(...api.handlers(), ...cvs.handlers());
    fakeAuth();
  });

  const seedCv = (name: string, ...versions: unknown[]) => {
    const cv = cvs.seed(name, ...versions);
    api.cvNames.set(cv.id, name);
    return cv;
  };
  const card = () =>
    screen.findByRole('region', { name: 'CV for this offer' }, { timeout: 10_000 });
  const pdfRequests = () =>
    api.requests.filter((r) => r.method === 'POST' && r.url.pathname.endsWith('/cv/pdf'));

  it('is chosen in the version shown, and its PDF goes into the CV folder', async () => {
    const user = userEvent.setup();
    seedCv('Other CV', content('en'));
    const cv = seedCv('Backend CV', content('en'), content('en'));
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    const etag = api.etag(offer.id);
    await renderApp(`/offers/${offer.id}`);

    const section = within(await card());
    expect(section.getByText('No CV chosen')).toBeInTheDocument();
    await section.findByRole('option', { name: 'Backend CV, version 2 (EN)' });
    await user.selectOptions(section.getByLabelText('Choose a saved CV'), cv.id);

    expect(await section.findByText('Backend CV v2')).toBeInTheDocument();
    expect(await section.findByRole('status')).toHaveTextContent(
      'CV saved. The PDF is in the CV folder.',
    );
    const put = api.requests.find((r) => r.method === 'PUT');
    expect(put?.url.pathname).toBe(`/api/v1/offers/${offer.id}/cv`);
    expect(put?.body).toEqual({ cvId: cv.id, versionNo: 2 });
    expect(put?.headers.get('If-Match')).toBe(etag);
    expect(put?.headers.get('Idempotency-Key')).toBeTruthy();
    await user.click(screen.getByRole('button', { name: /^Files/ }));
    expect(
      await within(screen.getByRole('region', { name: 'CV' })).findByText('Backend CV v2.pdf'),
    ).toBeInTheDocument();
  });

  it('chosen on the keyboard waits for the button, so an arrow saves nothing', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('en'));
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const section = within(await card());
    await section.findByRole('option', { name: /Backend CV/ });
    const list = section.getByLabelText('Choose a saved CV');
    expect(section.queryByRole('button', { name: 'Use this CV' })).not.toBeInTheDocument();
    list.focus();
    await user.keyboard('{ArrowDown}');
    fireEvent.change(list, { target: { value: cv.id } });

    // Only a choice that was not saved yet has the button.
    const use = section.getByRole('button', { name: 'Use this CV' });
    // A request sent by the choice itself would have arrived by now.
    await new Promise((resolve) => setTimeout(resolve, 100));
    expect(api.requests.some((r) => r.method === 'PUT')).toBe(false);
    expect(section.getByText('No CV chosen')).toBeInTheDocument();
    await user.click(use);
    expect(await section.findByText('Backend CV v1')).toBeInTheDocument();
    expect(api.requests.filter((r) => r.method === 'PUT')).toHaveLength(1);
  });

  it('stays chosen when the PDF cannot be made, which can then be asked for again', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('en'));
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    api.failCvPdf = 'pdf_unavailable';
    await renderApp(`/offers/${offer.id}`);

    const section = within(await card());
    await section.findByRole('option', { name: /Backend CV/ });
    await user.selectOptions(section.getByLabelText('Choose a saved CV'), cv.id);

    expect(await section.findByRole('alert')).toHaveTextContent('The PDF was not added.');
    expect(section.getByText('Backend CV v1')).toBeInTheDocument();

    api.failCvPdf = null;
    await user.click(section.getByRole('button', { name: 'Add the PDF to the CV folder' }));
    expect(await section.findByText(/The PDF is in the CV folder\./)).toBeInTheDocument();
    expect(section.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('is removed without a PDF request', async () => {
    const user = userEvent.setup();
    const offer = api.seed({
      title: 'Data Engineer',
      company: 'Umbrella',
      sentCvVersionId: 'cv-1-v1',
      sentCvLabel: 'Old CV v1',
    });
    await renderApp(`/offers/${offer.id}`);

    const section = within(await card());
    await user.click(section.getByRole('button', { name: 'Remove the CV' }));

    expect(await section.findByText('No CV chosen')).toBeInTheDocument();
    expect(api.requests.find((r) => r.method === 'PUT')?.body).toEqual({
      cvId: null,
      versionNo: null,
    });
    expect(pdfRequests()).toHaveLength(0);
  });

  it('is not set over a newer change of the offer', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('en'));
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const section = within(await card());
    await section.findByRole('option', { name: /Backend CV/ });
    api.changeElsewhere(offer.id, { title: 'Senior Data Engineer' });
    await user.selectOptions(section.getByLabelText('Choose a saved CV'), cv.id);

    expect(await section.findByRole('alert')).toHaveTextContent(
      'This offer was changed elsewhere.',
    );
    expect(api.offers.get(offer.id)?.offer.sentCvVersionId).toBeNull();
    expect(pdfRequests()).toHaveLength(0);
  });

  it('can be edited around: saving the details afterwards is not a conflict', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('en'));
    const offer = api.seed({ title: 'Data Engineer', company: 'Umbrella' });
    await renderApp(`/offers/${offer.id}`);

    const section = within(await card());
    await section.findByRole('option', { name: /Backend CV/ });
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    await user.type(screen.getByRole('textbox', { name: 'Notes' }), 'Ask about the team');
    await user.selectOptions(section.getByLabelText('Choose a saved CV'), cv.id);
    await section.findByText('Backend CV v1');
    await user.click(screen.getByRole('button', { name: 'Save changes' }));

    expect(await screen.findByText('Offer saved.')).toBeInTheDocument();
    expect(api.offers.get(offer.id)?.offer).toMatchObject({
      notes: 'Ask about the team',
      sentCvLabel: 'Backend CV v1',
    });
  });

  it('is chosen when adding an offer, and the page of the offer shows its PDF', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('pl'), content('pl'), content('pl'));
    await renderApp('/offers/new');

    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Dev',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await screen.findByRole('option', { name: 'Backend CV, version 3 (PL)' });
    await user.selectOptions(screen.getByLabelText('CV for this offer'), cv.id);
    await user.click(screen.getByRole('button', { name: 'Save offer' }));

    const section = within(await card());
    expect(section.getByText('Backend CV v3')).toBeInTheDocument();
    expect(await section.findByText(/The PDF is in the CV folder\./)).toBeInTheDocument();
    const created = api.requests.find(
      (r) => r.method === 'POST' && r.url.pathname === '/api/v1/offers',
    );
    expect(created?.body).toMatchObject({ cvId: cv.id, cvVersionNo: 3 });
  });

  it('says on the new offer page that the PDF could not be made', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('en'));
    api.failCvPdf = 'pdf_unavailable';
    await renderApp('/offers/new');

    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Dev',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await screen.findByRole('option', { name: /Backend CV/ });
    await user.selectOptions(screen.getByLabelText('CV for this offer'), cv.id);
    await user.click(screen.getByRole('button', { name: 'Save offer' }));

    expect(await within(await card()).findByRole('alert')).toHaveTextContent(
      'The PDF was not added.',
    );
  });

  it('is not needed to add an offer', async () => {
    const user = userEvent.setup();
    await renderApp('/offers/new');

    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Dev',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    expect(await screen.findByText('You have no saved CVs yet.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save offer' }));

    expect(await within(await card()).findByText('No CV chosen')).toBeInTheDocument();
    expect(pdfRequests()).toHaveLength(0);
    await waitFor(() => {
      expect(
        api.requests.find((r) => r.method === 'POST' && r.url.pathname === '/api/v1/offers')?.body,
      ).toMatchObject({ cvId: null, cvVersionNo: null });
    });
  });

  it('uses a new idempotency key when only the chosen CV changed', async () => {
    const user = userEvent.setup();
    const cv = seedCv('Backend CV', content('en'));
    // The API no longer knows the CV, so the first request fails.
    api.cvNames.clear();
    await renderApp('/offers/new');

    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Dev',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await screen.findByRole('option', { name: /Backend CV/ });
    await user.selectOptions(screen.getByLabelText('CV for this offer'), cv.id);
    await user.click(screen.getByRole('button', { name: 'Save offer' }));
    expect(
      await screen.findByText('This version of the CV no longer exists. Choose another CV.'),
    ).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('CV for this offer'), '');
    await user.click(screen.getByRole('button', { name: 'Save offer' }));
    await card();
    const keys = api.requests
      .filter((r) => r.method === 'POST' && r.url.pathname === '/api/v1/offers')
      .map((r) => r.headers.get('Idempotency-Key'));
    expect(new Set(keys).size).toBe(2);
  });
});
