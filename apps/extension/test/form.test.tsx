import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { translator } from '../src/shared/i18n';
import type { AccountState, Draft, Message, SaveResult } from '../src/shared/messages';
import { defaultSettings } from '../src/shared/settings';
import { initialValues, serverErrors, toRequest, validate } from '../src/sidepanel/formValues';
import { OfferForm } from '../src/sidepanel/OfferForm';
import { App } from '../src/sidepanel/App';
import { browser } from 'wxt/browser';
import { act, waitFor } from '@testing-library/react';

const send = vi.hoisted(() => vi.fn());
vi.mock('../src/shared/send', () => ({ send }));

const t = translator('en');
const OFFER_URL = 'https://justjoin.it/job-offer/acme-senior-dotnet-developer-warszawa';

const draft = (overrides: Partial<NonNullable<Draft['offer']>> = {}): Draft => ({
  url: OFFER_URL,
  capturedAt: '2026-11-20T10:00:00.000Z',
  offer: {
    url: OFFER_URL,
    source: 'JustJoinIt',
    externalId: 'acme-senior-dotnet-developer-warszawa',
    title: 'Senior .NET Developer',
    company: 'Acme',
    location: 'Warszawa',
    workMode: 'Hybrid',
    salary: [
      { min: 20000, max: 28000, currency: 'PLN', period: 'Month', gross: false },
      { min: 18000, max: 24000, currency: 'PLN', period: 'Month', gross: true },
    ],
    skills: [{ name: 'C#', level: 'advanced' }, { name: 'Azure' }],
    descriptionText: 'About the role',
    confidence: {},
    ...overrides,
  },
});

const account: AccountState = {
  mode: 'development',
  user: { email: 'ada@example.com', name: 'Ada' },
  lastEmail: 'ada@example.com',
};

describe('form values', () => {
  it('starts from the offer read from the page and the user defaults', () => {
    const values = initialValues(draft(), {
      ...defaultSettings(),
      defaultStage: 'Applied',
      cvLanguage: 'en',
    });

    expect(values).toMatchObject({
      title: 'Senior .NET Developer',
      company: 'Acme',
      workMode: 'Hybrid',
      salaryMin: '20000',
      salaryMax: '28000',
      salaryCurrency: 'PLN',
      salaryPeriod: 'Month',
      salaryGross: 'net',
      skills: 'C# (advanced), Azure',
      stage: 'Applied',
      cvLanguage: 'en',
    });
  });

  it('starts from the URL alone when the page could not be read', () => {
    const values = initialValues({ ...draft(), offer: null }, defaultSettings());

    expect(values).toMatchObject({ url: OFFER_URL, title: '', company: '', description: '' });
  });

  it('builds the API request, with the technologies added to the description', () => {
    const values = {
      ...initialValues(draft(), defaultSettings()),
      salaryMin: '20 000',
      salaryMax: '28000,50',
      salaryCurrency: 'pln',
    };

    expect(toRequest(values, t)).toEqual({
      url: OFFER_URL,
      title: 'Senior .NET Developer',
      company: 'Acme',
      location: 'Warszawa',
      workMode: 'Hybrid',
      salaryMin: 20000,
      salaryMax: 28000.5,
      salaryCurrency: 'PLN',
      salaryPeriod: 'Month',
      salaryIsGross: false,
      descriptionText: 'About the role\n\nTech stack: C# (advanced), Azure',
      applyUrl: null,
      cvLanguage: null,
      notes: null,
      stage: 'Saved',
    });
  });

  it('sends no salary details without an amount', () => {
    const values = { ...initialValues(draft(), defaultSettings()), salaryMin: '', salaryMax: '' };

    expect(toRequest(values, t)).toMatchObject({
      salaryMin: null,
      salaryMax: null,
      salaryCurrency: null,
      salaryPeriod: null,
      salaryIsGross: null,
    });
  });

  it('checks the required fields, links and the salary range', () => {
    const values = {
      ...initialValues({ ...draft(), offer: null }, defaultSettings()),
      url: 'javascript:alert(1)',
      salaryMin: '30000',
      salaryMax: '20000',
    };

    expect(validate(values, t)).toEqual({
      title: 'Required.',
      company: 'Required.',
      url: 'Enter an http(s) link.',
      salaryMax: 'The lower amount is above the upper one.',
    });
  });

  it('applies the limits of the API, so a queued offer is not rejected later', () => {
    const values = {
      ...initialValues(draft(), defaultSettings()),
      title: 'x'.repeat(301),
      company: 'y'.repeat(201),
      salaryMin: '10000000',
      salaryCurrency: 'zł',
      notes: 'n'.repeat(20_001),
      // Within the limit alone, over it with the technologies added.
      description: 'd'.repeat(60_000),
    };

    expect(validate(values, t)).toEqual({
      title: 'At most 300 characters.',
      company: 'At most 200 characters.',
      notes: 'At most 20000 characters.',
      description: 'At most 60000 characters.',
      salaryMin: 'Must be below 10,000,000.',
      salaryCurrency: 'Use a three-letter code, e.g. PLN.',
    });
    expect(validate({ ...values, ...initialValues(draft(), defaultSettings()) }, t)).toEqual({});
  });

  it('maps the API validation errors to the fields', () => {
    expect(serverErrors({ Title: ['Too long.'], SalaryMax: ['Too high.'], Other: ['x'] })).toEqual({
      title: 'Too long.',
      salaryMax: 'Too high.',
    });
  });
});

describe('side panel form', () => {
  beforeEach(() => {
    send.mockReset();
  });

  const renderForm = (initial = initialValues(draft(), defaultSettings())) =>
    render(
      <OfferForm
        t={t}
        tabId={7}
        initial={initial}
        unreadable={false}
        account={account}
        onSignedIn={vi.fn()}
      />,
    );

  const saves = () =>
    send.mock.calls
      .map(([message]) => message as Message)
      .filter((message): message is Extract<Message, { type: 'save' }> => message.type === 'save');

  it('saves the checked offer and links to it', async () => {
    send.mockResolvedValue({
      kind: 'saved',
      offer: {
        id: 'offer-1',
        title: 'Senior .NET Developer',
        company: 'Acme',
        stage: 'Saved',
        appliedAt: null,
      },
    } satisfies SaveResult);
    const user = userEvent.setup();
    renderForm();

    await user.clear(screen.getByLabelText('Company'));
    await user.type(screen.getByLabelText('Company'), 'Acme Poland');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Saved.');
    expect(screen.getByRole('link', { name: 'Open in JustMakeAwsomeCv' })).toHaveAttribute(
      'href',
      'http://localhost:5173/offers/offer-1',
    );
    expect(saves()).toHaveLength(1);
    expect(saves()[0]).toMatchObject({ tabId: 7, offer: { company: 'Acme Poland' } });
  });

  it('does not send an offer without the required fields', async () => {
    const user = userEvent.setup();
    renderForm({ ...initialValues(draft(), defaultSettings()), title: '' });

    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(screen.getByLabelText('Job title')).toHaveAccessibleDescription('Required.');
    expect(send).not.toHaveBeenCalled();
  });

  it('retries with the same idempotency key until the values change', async () => {
    send.mockResolvedValue({ kind: 'error', code: 'http_422' } satisfies SaveResult);
    const user = userEvent.setup();
    renderForm();

    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Saving failed (code: http_422).');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await user.type(screen.getByLabelText('Note'), 'Referral from Bob');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    const keys = saves().map((message) => message.idempotencyKey);
    expect(keys).toHaveLength(3);
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[0]);
  });

  it('tells the user when the offer waits for the server', async () => {
    send.mockResolvedValue({ kind: 'queued' } satisfies SaveResult);
    const user = userEvent.setup();
    renderForm();

    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'The server cannot be reached. The offer is waiting and will be sent automatically.',
    );
  });

  it('shows the server validation errors next to the fields', async () => {
    send.mockResolvedValue({
      kind: 'invalid',
      errors: { Location: ['Too long.'] },
    } satisfies SaveResult);
    const user = userEvent.setup();
    renderForm();

    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('The server rejected some fields.');
    expect(screen.getByLabelText('Location')).toHaveAccessibleDescription('Too long.');
  });

  it('offers to sign in again when the session has ended, keeping the form', async () => {
    send.mockResolvedValue({ kind: 'signedOut' } satisfies SaveResult);
    const user = userEvent.setup();
    renderForm();

    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Your session has ended.');
    expect(screen.getByLabelText('E-mail')).toHaveValue('ada@example.com');
    expect(screen.getByLabelText('Job title')).toHaveValue('Senior .NET Developer');
    expect(document.querySelector('form form')).toBeNull();
  });

  it('shows page text as text, never as markup', () => {
    renderForm({
      ...initialValues(draft({ title: '<img src=x onerror=alert(1)>' }), defaultSettings()),
    });

    expect(screen.getByLabelText('Job title')).toHaveValue('<img src=x onerror=alert(1)>');
    expect(document.querySelector('img')).toBeNull();
  });
});

describe('side panel', () => {
  beforeEach(() => {
    send.mockReset();
    window.history.replaceState({}, '', '/sidepanel.html?tab=7');
  });

  it('asks before a new read of the page replaces the edits in the form', async () => {
    send.mockImplementation((message: Message) =>
      Promise.resolve(
        message.type === 'account' ? account : message.type === 'draft' ? draft() : undefined,
      ),
    );
    const user = userEvent.setup();
    render(<App />);
    const note = await screen.findByLabelText('Note');
    await user.type(note, 'Referral from Bob');

    // The user clicks the page's button again: a new draft of the same tab.
    await act(() =>
      browser.storage.session.set({
        'draft.7': { ...draft({ title: 'Read again' }), capturedAt: '2026-11-20T11:00:00.000Z' },
      }),
    );

    expect(await screen.findByText(/The page was read again/)).toBeVisible();
    expect(screen.getByLabelText('Note')).toHaveValue('Referral from Bob');
    expect(screen.getByLabelText('Job title')).toHaveValue('Senior .NET Developer');

    await user.click(screen.getByRole('button', { name: 'Replace' }));
    await waitFor(() => {
      expect(screen.getByLabelText('Job title')).toHaveValue('Read again');
    });
    expect(screen.getByLabelText('Note')).toHaveValue('');
  });

  it('shows a new read of the page right away when nothing was edited', async () => {
    send.mockImplementation((message: Message) =>
      Promise.resolve(
        message.type === 'account' ? account : message.type === 'draft' ? draft() : undefined,
      ),
    );
    render(<App />);
    await screen.findByLabelText('Note');

    await act(() =>
      browser.storage.session.set({
        'draft.7': { ...draft({ title: 'Read again' }), capturedAt: '2026-11-20T11:00:00.000Z' },
      }),
    );

    await waitFor(() => {
      expect(screen.getByLabelText('Job title')).toHaveValue('Read again');
    });
    expect(screen.queryByText(/The page was read again/)).toBeNull();
  });
});
