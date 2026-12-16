import { emptyState, toDocument } from '@jmac/cv-engine';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

const page = () => within(screen.getByRole('main'));
/** Appears once the session is restored. */
const recent = async (name: string) => within(await page().findByRole('region', { name }));

describe('home page', { timeout: 20_000 }, () => {
  let cvs: FakeCvApi;
  let offers: FakeOffersApi;

  beforeEach(async () => {
    await i18n.changeLanguage('en');
    cvs = new FakeCvApi();
    offers = new FakeOffersApi();
    server.use(...cvs.handlers(), ...offers.handlers());
  });

  it('leads to the saved offers, the creator and the other places', async () => {
    fakeAuth();
    await renderApp('/');

    expect(page().getByRole('heading', { level: 1, name: 'JustMakeAwesomeCv' })).toBeVisible();
    const links = within(page().getByRole('navigation', { name: 'More' }));
    for (const [link, href] of [
      [page().getByRole('link', { name: 'Saved job offers' }), '/offers'],
      [page().getByRole('link', { name: 'CV creator' }), '/editor'],
      [links.getByRole('link', { name: 'Add an offer' }), '/offers/new'],
      [links.getByRole('link', { name: 'My CVs' }), '/cvs'],
      [links.getByRole('link', { name: 'My skills' }), '/profile'],
      [links.getByRole('link', { name: 'Statistics' }), '/stats'],
    ] as const) {
      expect(link).toHaveAttribute('href', href);
    }
  });

  it('shows the last changed offers and CVs, each leading to its page', async () => {
    fakeAuth();
    const offer = offers.seed({ title: 'Developer', company: 'Acme', stage: 'TechnicalInterview' });
    const content = toDocument(emptyState('en'));
    const main = cvs.seed('Main CV', content);
    main.isMaster = true;
    const others = Array.from({ length: 5 }, (_, i) => cvs.seed(`CV ${String(i + 1)}`, content));
    await renderApp('/');

    const link = await (
      await recent('Last changed offers')
    ).findByRole('link', { name: 'Developer' });
    expect(link).toHaveAttribute('href', `/offers/${offer.id}`);
    expect(
      await (
        await recent('Last changed offers')
      ).findByText(/^Acme · Technical interview · changed /),
    ).toBeVisible();
    const query = offers.requests.find((r) => r.url.pathname === '/api/v1/offers')?.url;
    expect(query?.searchParams.get('sort')).toBe('updated');
    expect(query?.searchParams.get('limit')).toBe('5');

    // By date, not the main CV first, and at most five.
    await (await recent('Last changed CVs')).findByRole('link', { name: 'CV 5' });
    const shown = (await recent('Last changed CVs')).getAllByRole('link');
    expect(shown.map((l) => l.textContent)).toEqual(['CV 5', 'CV 4', 'CV 3', 'CV 2', 'CV 1']);
    expect(shown[0]).toHaveAttribute('href', `/editor/${String(others[4]?.id)}`);
  });

  it('shows a new offer at once after coming back', async () => {
    const user = userEvent.setup();
    fakeAuth();
    const router = await renderApp('/');
    expect(await page().findByText('No offers yet. Add the first one.')).toBeVisible();

    await user.click(page().getByRole('link', { name: 'Add an offer' }));
    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Tester',
    );
    await user.type(screen.getByLabelText(/Company/), 'Hooli');
    await user.click(screen.getByRole('button', { name: 'Save offer' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toMatch(/^\/offers\/(?!new)/);
    });

    // Well within the time for which the list read before counts as fresh.
    await router.navigate({ to: '/' });
    expect(await page().findByRole('link', { name: 'Tester' })).toBeVisible();
  });

  it('says when there are no offers and no CVs yet', async () => {
    fakeAuth();
    await renderApp('/');

    expect(await page().findByText('No offers yet. Add the first one.')).toBeVisible();
    expect(await page().findByText('No saved CVs yet.')).toBeVisible();
  });

  it('keeps working when one list fails, and tries again', async () => {
    fakeAuth();
    offers.seed({ title: 'Developer', company: 'Acme' });
    let failing = true;
    server.use(
      http.get('*/api/v1/offers', () =>
        failing
          ? HttpResponse.json(
              { status: 500, title: 'unknown', code: 'unknown' },
              { status: 500, headers: { 'Content-Type': 'application/problem+json' } },
            )
          : undefined,
      ),
    );
    await renderApp('/');

    const alert = await (await recent('Last changed offers')).findByRole('alert');
    expect(await page().findByText('No saved CVs yet.')).toBeVisible();
    expect(page().getByRole('link', { name: 'Saved job offers' })).toBeVisible();

    failing = false;
    await userEvent.click(within(alert).getByRole('button', { name: 'Try again' }));
    expect(await page().findByRole('link', { name: 'Developer' })).toBeVisible();
  });

  it('sends a guest to the sign-in and back, without asking the account for anything', async () => {
    const user = userEvent.setup();
    fakeAuth(null);
    const router = await renderApp('/');
    await screen.findByRole('link', { name: 'Sign in' });

    expect(page().queryByRole('region')).not.toBeInTheDocument();
    expect([...cvs.requests, ...offers.requests]).toEqual([]);

    await user.click(page().getByRole('link', { name: 'Saved job offers' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/signin');
    });
    expect(router.state.location.search).toEqual({ redirect: '/offers' });
    expect([...cvs.requests, ...offers.requests]).toEqual([]);
  });

  it('switches the interface to Polish', async () => {
    fakeAuth(null);
    await renderApp('/');

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Language' }), 'pl');

    expect(await page().findByRole('link', { name: 'Zapisane oferty pracy' })).toBeVisible();
    expect(page().getByRole('link', { name: 'Kreator CV' })).toBeVisible();
  });
});
