import { emptyState, type CvState } from '@jmac/cv-engine';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { del, get, set } from 'idb-keyval';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { GUEST_KEYS } from '../../shared/guestStorage';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

const content = (fullName: string, lang: 'en' | 'pl' = 'en') => {
  const cv: CvState = emptyState(lang);
  cv.personal.fullName = fullName;
  return cv;
};

describe('My CVs', () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    localStorage.clear();
    sessionStorage.clear();
    await Promise.all([del(GUEST_KEYS.current), del(GUEST_KEYS.saved)]);
    await i18n.changeLanguage('en');
    api = new FakeCvApi();
    server.use(...api.handlers());
    fakeAuth();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  it('lists the CVs and the main CV of each language', async () => {
    const master = api.seed('Polish main', content('Jan', 'pl'));
    master.isMaster = true;
    api.seed('Backend EN', content('Jane'));

    await renderApp('/cvs');

    const table = await screen.findByRole('table');
    expect(within(table).getAllByRole('row')).toHaveLength(3);
    expect(within(table).getByRole('link', { name: 'Backend EN' })).toBeInTheDocument();
    const masters = screen.getByRole('region', { name: 'Main CVs' });
    expect(within(masters).getByRole('link', { name: 'Polish main' })).toBeInTheDocument();
    expect(within(masters).getByText('Not set')).toBeInTheDocument();
  });

  it('makes a CV the main one and deletes another', async () => {
    const user = userEvent.setup();
    api.seed('Keep me', content('Jane'));
    api.seed('Remove me', content('John'));
    await renderApp('/cvs');

    await user.click(await screen.findByRole('button', { name: 'Make main: Keep me' }));
    expect(await screen.findByText('"Keep me" is now your main CV (English).')).toBeInTheDocument();
    await set('jmac:cv:draft:' + String([...api.cvs.values()][1]?.id), { name: 'x', cv: {} });
    await user.click(screen.getByRole('button', { name: 'Delete: Remove me' }));

    await waitFor(() => {
      expect(screen.queryByRole('link', { name: 'Remove me' })).not.toBeInTheDocument();
    });
    const masters = screen.getByRole('region', { name: 'Main CVs' });
    expect(within(masters).getByRole('link', { name: 'Keep me' })).toBeInTheDocument();
    expect(api.requests.find((r) => r.method === 'PUT')?.body).toEqual({
      cvId: [...api.cvs.values()][0]?.id,
    });
    // Unsaved edits of the deleted CV are removed with it.
    expect(await get('jmac:cv:draft:cv-2')).toBeUndefined();
  });

  it('shows the version history with a preview and restores an old version', async () => {
    const user = userEvent.setup();
    const cv = api.seed('History', content('First'), content('Second'));
    await renderApp('/cvs');

    await user.click(await screen.findByRole('button', { name: 'Versions: History' }));
    const dialog = screen.getByRole('dialog', { name: 'Versions of "History"' });
    await user.click(await within(dialog).findByRole('button', { name: /Version 1/ }));

    expect(await within(dialog).findByTitle('Preview of version 1')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Restore this version' }));

    expect(await screen.findByText('Version 1 restored as version 3.')).toBeInTheDocument();
    expect(api.current(cv.id)?.content).toMatchObject({ personal: { fullName: 'First' } });
    expect(api.current(cv.id)?.createdBy).toBe('Restore');
  });

  it('creates a new CV and opens it in the editor', async () => {
    const user = userEvent.setup();
    await renderApp('/cvs');

    await user.click(await screen.findByRole('button', { name: 'New CV' }));

    expect(
      await screen.findByRole('textbox', { name: 'CV name' }, { timeout: 10_000 }),
    ).toHaveValue('Untitled CV');
    expect(api.requests.find((r) => r.method === 'POST')?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f-]{36}$/,
    );
  });

  it('moves the CVs kept in this browser to the account', async () => {
    const user = userEvent.setup();
    await set(GUEST_KEYS.current, content('Guest Current'));
    await set(GUEST_KEYS.saved, [
      { id: 's1', name: 'Saved in browser', updatedAt: 1, data: content('Guest Saved') },
    ]);
    await renderApp('/cvs');

    expect(
      await screen.findByText(/CVs saved in this browser \(guest mode\): 2\./),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Move to my account' }));

    expect(await screen.findByText('CVs moved to your account: 2.')).toBeInTheDocument();
    expect([...api.cvs.values()].map((cv) => cv.name).sort()).toEqual([
      'Guest Current',
      'Saved in browser',
    ]);
    expect(
      api.requests.filter((r) => r.method === 'POST').map((r) => r.headers.get('Idempotency-Key')),
    ).toEqual([expect.stringMatching(/^guest-/), expect.stringMatching(/^guest-/)]);
    expect(await get(GUEST_KEYS.current)).toBeUndefined();
    expect(await get(GUEST_KEYS.saved)).toEqual([]);
    expect(screen.queryByRole('button', { name: 'Move to my account' })).not.toBeInTheDocument();
  });

  it('keeps the CVs that could not be moved for a later retry', async () => {
    const user = userEvent.setup();
    await set(GUEST_KEYS.saved, [
      { id: 's1', name: 'First', updatedAt: 1, data: content('One') },
      { id: 's2', name: 'Second', updatedAt: 2, data: content('Two') },
    ]);
    let calls = 0;
    server.use(
      http.post('*/api/v1/cvs', () => {
        calls++;
        return calls === 2 ? HttpResponse.json({ code: 'boom' }, { status: 500 }) : undefined;
      }),
    );
    await renderApp('/cvs');

    await user.click(await screen.findByRole('button', { name: 'Move to my account' }));

    expect(await screen.findByText('Some CVs could not be moved. Try again.')).toBeInTheDocument();
    const left: { name: string }[] = (await get(GUEST_KEYS.saved)) ?? [];
    expect(left.map((item) => item.name)).toEqual(['Second']);
    expect(screen.getByText(/CVs saved in this browser \(guest mode\): 1\./)).toBeInTheDocument();
  });

  it('shows an error with a retry when the CVs cannot be loaded', async () => {
    const user = userEvent.setup();
    let fail = true;
    server.use(
      http.get('*/api/v1/cvs', () =>
        fail ? HttpResponse.json({ code: 'unexpected' }, { status: 500 }) : HttpResponse.json([]),
      ),
    );
    await renderApp('/cvs');

    expect(await screen.findByRole('alert')).toHaveTextContent('Something went wrong');
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));

    expect(await screen.findByText('You have no CVs in your account yet.')).toBeInTheDocument();
  });

  it('moves guest CVs with the same content but different names', async () => {
    const user = userEvent.setup();
    const same = content('Same Person');
    await set(GUEST_KEYS.current, same);
    await set(GUEST_KEYS.saved, [
      { id: 's1', name: 'Backend version', updatedAt: 1, data: same },
      { id: 's2', name: 'Frontend version', updatedAt: 2, data: same },
    ]);
    await renderApp('/cvs');

    await user.click(await screen.findByRole('button', { name: 'Move to my account' }));

    expect(await screen.findByText('CVs moved to your account: 3.')).toBeInTheDocument();
    expect([...api.cvs.values()].map((cv) => cv.name).sort()).toEqual([
      'Backend version',
      'Frontend version',
      'Same Person',
    ]);
    const keys = api.requests
      .filter((r) => r.method === 'POST')
      .map((r) => r.headers.get('Idempotency-Key'));
    expect(new Set(keys).size).toBe(3);
  });
});
