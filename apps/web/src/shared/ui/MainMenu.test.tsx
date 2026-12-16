import { emptyState } from '@jmac/cv-engine';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear } from 'idb-keyval';
import i18n from '../../i18n';
import { resetCloudEditor } from '../../features/cv-editor/cloudStore';
import { resetEditorStore } from '../../features/cv-editor/store';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

const menu = () => screen.getByRole('navigation', { name: 'Main navigation' });
const current = () =>
  within(menu())
    .getAllByRole('link')
    .filter((link) => link.getAttribute('aria-current') === 'page')
    .map((link) => link.textContent);

// The first test also loads the lazy editor route, which is slow on a cold CI runner.
describe('main menu', { timeout: 20_000 }, () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    resetEditorStore();
    resetCloudEditor();
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    api = new FakeCvApi();
    server.use(...api.handlers(), ...new FakeOffersApi().handlers());
  });

  it('has the same entries on the home page, in the creator and on the account pages', async () => {
    const user = userEvent.setup();
    fakeAuth();
    await renderApp('/');
    const expected = [
      ['Home', '/'],
      ['CV creator', '/editor'],
      ['My CVs', '/cvs'],
      ['Offers', '/offers'],
      ['My skills', '/profile'],
      ['Statistics', '/stats'],
      ['Settings', '/settings'],
    ];
    const entries = () =>
      within(menu())
        .getAllByRole('link')
        .map((link) => [link.textContent, link.getAttribute('href')]);
    expect(entries()).toEqual(expected);
    expect(current()).toEqual(['Home']);

    await user.click(within(menu()).getByRole('link', { name: 'CV creator' }));
    await screen.findByLabelText('Full name', undefined, { timeout: 10_000 });
    await i18n.changeLanguage('en');
    await waitFor(() => {
      expect(entries()).toEqual(expected);
    });
    expect(current()).toEqual(['CV creator']);

    await user.click(within(menu()).getByRole('link', { name: 'My CVs' }));
    await screen.findByRole('heading', { name: 'My CVs' });
    expect(entries()).toEqual(expected);
    expect(current()).toEqual(['My CVs']);
  });

  it('marks the creator while a CV of the account is open', async () => {
    fakeAuth();
    const cv = api.seed('Backend CV', emptyState('en'));

    await renderApp(`/editor/${cv.id}`);
    await screen.findByRole('textbox', { name: 'CV name' }, { timeout: 10_000 });

    expect(current()).toEqual(['CV creator']);
  });

  it('opens and folds with the keyboard, and Escape gives the focus back', async () => {
    const user = userEvent.setup();
    fakeAuth();
    await renderApp('/');
    const toggle = screen.getByRole('button', { name: 'Menu' });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');

    toggle.focus();
    await user.keyboard('{Enter}');
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    await user.tab();
    expect(within(menu()).getByRole('link', { name: 'Home' })).toHaveFocus();

    await user.keyboard('{Escape}');
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(toggle).toHaveFocus();

    // Choosing an entry folds it too.
    await user.keyboard('{Enter}');
    await user.click(within(menu()).getByRole('link', { name: 'My CVs' }));
    await screen.findByRole('heading', { name: 'My CVs' });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
  });

  it('leads a guest to the sign-in page and back to the chosen page', async () => {
    const user = userEvent.setup();
    fakeAuth(null);
    const router = await renderApp('/editor');
    await screen.findByLabelText('Full name', undefined, { timeout: 10_000 });

    await user.click(within(menu()).getByRole('link', { name: 'My CVs' }));

    await screen.findByRole('heading', { name: 'Sign in' });
    expect(router.state.location.search).toEqual({ redirect: '/cvs' });
  });
});
