import { emptyState } from '@jmac/cv-engine';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear, get, set } from 'idb-keyval';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { resetAuth } from '../../shared/auth';
import * as desktopApp from '../../shared/auth/desktopApp';
import { createLocalAuth } from '../../shared/auth/localAuth';
import { fakeAuth } from '../../test/auth';
import { chooseFromMore } from '../../test/editorMenu';
import { FakeCvApi } from '../../test/fakeApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { resetCloudEditor } from './cloudStore';
import { resetEditorStore, STORAGE_KEYS, useEditorStore } from './store';

// IndexedDB can fail (private mode, full disk): tests switch the failure on through this flag.
const storage = vi.hoisted(() => ({ failing: false }));
vi.mock('idb-keyval', async (importOriginal) => {
  const actual = await importOriginal<typeof import('idb-keyval')>();
  return {
    ...actual,
    set: (...args: Parameters<typeof actual.set>) =>
      storage.failing ? Promise.reject(new Error('QuotaExceededError')) : actual.set(...args),
  };
});

const content = (fullName: string, lang: 'en' | 'pl' = 'en') => {
  const cv = emptyState(lang);
  cv.personal.fullName = fullName;
  return cv;
};

let api: FakeCvApi;

async function openEditor(path = '/editor') {
  const router = await renderApp(path);
  await screen.findByRole('button', { name: 'Download PDF' }, { timeout: 10_000 });
  return router;
}

const guestName = () => useEditorStore.getState().cv.personal.fullName;
const storedName = async () =>
  (await get<{ personal: { fullName: string } }>(STORAGE_KEYS.current))?.personal.fullName;

describe('saving the CV to the app and opening one from it', { timeout: 20_000 }, () => {
  beforeEach(async () => {
    storage.failing = false;
    resetEditorStore();
    resetCloudEditor();
    await clear();
    localStorage.clear();
    sessionStorage.clear();
    await i18n.changeLanguage('en');
    await set(STORAGE_KEYS.current, content('Guest Ada'));
    api = new FakeCvApi();
    server.use(...api.handlers());
    fakeAuth();
  });

  it('saves a new main CV once, goes on in it and forgets the copy of this browser', async () => {
    const user = userEvent.setup();
    const router = await openEditor();
    await user.click(screen.getByRole('button', { name: 'Save' }));
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });
    const name = within(dialog).getByRole('textbox', { name: 'CV name' });
    expect(name).toHaveValue('Guest Ada');
    await user.clear(name);
    expect(within(dialog).getByRole('button', { name: 'Save' })).toBeDisabled();
    await user.type(name, 'Backend CV');
    await user.click(within(dialog).getByRole('checkbox', { name: 'Main CV (EN)' }));
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"Backend CV" saved to the app (version 1).')).toBeVisible();
    const [saved] = [...api.cvs.values()];
    expect(api.cvs.size).toBe(1);
    expect(saved).toMatchObject({ name: 'Backend CV', isMaster: true });
    expect(api.current(saved?.id ?? '')?.content).toMatchObject({
      personal: { fullName: 'Guest Ada' },
    });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/editor/${saved?.id ?? ''}`);
    });
    expect(await screen.findByRole('textbox', { name: 'CV name' })).toHaveValue('Backend CV');
    expect(await get(STORAGE_KEYS.current)).toBeUndefined();
  });

  it('an edit typed just before saving is saved and does not come back as a guest CV', async () => {
    const user = userEvent.setup();
    await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });
    useEditorStore.getState().setPath('personal.fullName', 'Just Typed');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await screen.findByRole('textbox', { name: 'CV name' });
    expect(api.current('cv-1')?.content).toMatchObject({ personal: { fullName: 'Just Typed' } });
    await new Promise((resolve) => setTimeout(resolve, 400));
    expect(await get(STORAGE_KEYS.current)).toBeUndefined();
  });

  it('saves a new version of a saved CV in the same language and makes it main', async () => {
    const user = userEvent.setup();
    const english = api.seed('English CV', content('Old'));
    api.seed('Polish CV', content('Stary', 'pl'));
    await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });

    await user.click(await within(dialog).findByRole('radio', { name: /new version/ }));
    const which = within(dialog).getByRole('combobox', { name: 'Saved CV (EN)' });
    expect(within(which).queryByRole('option', { name: 'Polish CV' })).not.toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Save' })).toBeDisabled();
    await user.selectOptions(which, 'English CV');
    await user.click(within(dialog).getByRole('checkbox', { name: 'Main CV (EN)' }));
    await waitFor(() => {
      expect(within(dialog).getByRole('button', { name: 'Save' })).toBeEnabled();
    });
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"English CV" saved to the app (version 2).')).toBeVisible();
    expect(api.current(english.id)?.content).toMatchObject({ personal: { fullName: 'Guest Ada' } });
    expect(english).toMatchObject({ name: 'English CV', isMaster: true });
  });

  it('a CV changed elsewhere since it was chosen is not overwritten unasked', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Shared CV', content('Old'));
    await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });
    await user.click(await within(dialog).findByRole('radio', { name: /new version/ }));
    await user.selectOptions(within(dialog).getByRole('combobox'), 'Shared CV');
    const save = within(dialog).getByRole('button', { name: 'Save' });
    await waitFor(() => {
      expect(save).toBeEnabled();
    });
    api.changeElsewhere(cv.id, content('From the desktop'));

    await user.click(save);

    const alert = await within(dialog).findByRole('alert');
    expect(cv.versions).toHaveLength(2);
    expect(guestName()).toBe('Guest Ada');
    await user.click(within(alert).getByRole('button', { name: 'Save mine as a new version' }));
    expect(await screen.findByText('"Shared CV" saved to the app (version 3).')).toBeVisible();
    expect(
      cv.versions.map(
        (version) => (version.content as { personal: { fullName: string } }).personal.fullName,
      ),
    ).toEqual(['Old', 'From the desktop', 'Guest Ada']);
  });

  it('keeps the guest CV when saving fails, and a retry makes one CV', async () => {
    const user = userEvent.setup();
    let failures = 1;
    server.use(
      http.post('*/api/v1/cvs', () =>
        failures-- > 0 ? HttpResponse.json({ code: 'x' }, { status: 503 }) : undefined,
      ),
    );
    await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });
    const save = within(dialog).getByRole('button', { name: 'Save' });
    const keys: (string | null)[] = [];
    server.events.on('request:start', ({ request }) => {
      if (request.method === 'POST') {
        keys.push(request.headers.get('Idempotency-Key'));
      }
    });

    await user.click(save);
    expect(await within(dialog).findByRole('alert')).toBeVisible();
    expect(await storedName()).toBe('Guest Ada');
    await user.click(save);

    expect(await screen.findByText('"Guest Ada" saved to the app (version 1).')).toBeVisible();
    expect(api.cvs.size).toBe(1);
    expect(new Set(keys).size).toBe(1);
    server.events.removeAllListeners();
  });

  it('stays on the guest CV when it was edited while saving', async () => {
    const user = userEvent.setup();
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    server.use(
      http.post('*/api/v1/cvs', async () => {
        await gate;
        return undefined;
      }),
    );
    const router = await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));
    useEditorStore.getState().setPath('personal.fullName', 'Edited meanwhile');
    release();

    expect(await screen.findByText('"Guest Ada" saved to the app (version 1).')).toBeVisible();
    await waitFor(() => {
      expect(router.state.location.href).toBe('/editor');
    });
    expect(guestName()).toBe('Edited meanwhile');
    await waitFor(async () => {
      expect(await storedName()).toBe('Edited meanwhile');
    });
  });

  it('says when the CV was saved but could not be made main', async () => {
    const user = userEvent.setup();
    api.seed('English CV', content('Old'));
    server.use(
      http.put('*/api/v1/cvs/masters/:language', () => new HttpResponse(null, { status: 500 })),
    );
    await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });
    await user.click(await within(dialog).findByRole('radio', { name: /new version/ }));
    await user.selectOptions(within(dialog).getByRole('combobox'), 'English CV');
    await user.click(within(dialog).getByRole('checkbox'));
    await waitFor(() => {
      expect(within(dialog).getByRole('button', { name: 'Save' })).toBeEnabled();
    });
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText(/could not be made the main CV/)).toBeVisible();
    expect(api.current('cv-1')?.versionNo).toBe(2);
  });

  it('opens a found CV and keeps the unsaved guest CV in this browser', async () => {
    const user = userEvent.setup();
    api.seed('Backend CV', content('Backend'));
    api.seed('Frontend CV', content('Frontend'));
    const router = await openEditor();
    useEditorStore.getState().setPath('personal.fullName', 'Not stored yet');
    await chooseFromMore(user, 'Open from the app');
    const dialog = await screen.findByRole('dialog', { name: 'Open a saved CV' });
    await within(dialog).findByText('Frontend CV');
    await user.type(within(dialog).getByRole('searchbox'), 'backEND');
    expect(within(dialog).queryByText('Frontend CV')).not.toBeInTheDocument();
    await user.clear(within(dialog).getByRole('searchbox'));
    await user.type(within(dialog).getByRole('searchbox'), 'zzz');
    expect(within(dialog).getByText('No CV matches.')).toBeVisible();
    await user.clear(within(dialog).getByRole('searchbox'));
    await user.click(within(dialog).getByRole('button', { name: 'Open: Backend CV' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/editor/cv-1');
    });
    expect(await screen.findByRole('textbox', { name: 'CV name' })).toHaveValue('Backend CV');
    expect(await storedName()).toBe('Not stored yet');
    await router.navigate({ to: '/editor' });
    await waitFor(() => {
      expect(guestName()).toBe('Not stored yet');
    });
  });

  it('asks before opening another CV when the browser cannot store this one', async () => {
    const user = userEvent.setup();
    api.seed('Backend CV', content('Backend'));
    const router = await openEditor();
    storage.failing = true;
    useEditorStore.getState().setPath('personal.fullName', 'Only in memory');
    await waitFor(() => {
      expect(useEditorStore.getState().storageError).toBe(true);
    });
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    await chooseFromMore(user, 'Open from the app');
    await user.click(await screen.findByRole('button', { name: 'Open: Backend CV' }));

    expect(confirm).toHaveBeenCalledOnce();
    expect(router.state.location.pathname).toBe('/editor');
    expect(guestName()).toBe('Only in memory');
  });

  it('closes with Escape, gives the focus back and clears the address', async () => {
    const user = userEvent.setup();
    const router = await openEditor();
    await chooseFromMore(user, 'Open from the app');
    await screen.findByRole('dialog');
    expect(screen.getByRole('searchbox')).toHaveFocus();

    await user.keyboard('{Escape}');

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });
    expect(router.state.location.href).toBe('/editor');
    expect(screen.getByRole('button', { name: 'More' })).toHaveFocus();
  });

  it('saves and goes on to the PDF of the saved CV, once', async () => {
    const user = userEvent.setup();
    const router = await openEditor('/editor?app=save');
    const dialog = await screen.findByRole('dialog', { name: 'Save the CV to the app' });

    await user.click(within(dialog).getByRole('button', { name: 'Save and download PDF' }));

    // Here the preview has no size, so the print waits for it: the preview is shown for that.
    expect(await screen.findByRole('textbox', { name: 'CV name' })).toHaveValue('Guest Ada');
    expect(router.state.location.href).toBe('/editor/cv-1?print=true');
    expect(screen.getByRole('button', { name: /Edit/ })).toBeInTheDocument();
    expect(api.cvs.size).toBe(1);
  });

  it('signed out, Save says what this browser keeps and goes to the app after signing in', async () => {
    const user = userEvent.setup();
    const open = vi.spyOn(desktopApp, 'openDesktopApp').mockImplementation(() => undefined);
    resetAuth(createLocalAuth(''));
    const router = await openEditor();

    await user.click(screen.getByRole('button', { name: 'Save' }));
    const dialog = screen.getByRole('dialog', { name: 'Save the CV' });
    expect(open).not.toHaveBeenCalled();
    await user.click(within(dialog).getByRole('button', { name: 'Save to the app' }));

    expect(open).toHaveBeenCalledExactlyOnceWith('/editor?app=save');
    await waitFor(() => {
      expect(router.state.location.href).toBe('/signin?redirect=%2Feditor%3Fapp%3Dsave');
    });
  });

  it('signed out, asks to sign in through the desktop app and comes back to the same step', async () => {
    const user = userEvent.setup();
    const open = vi.spyOn(desktopApp, 'openDesktopApp').mockImplementation(() => undefined);
    resetAuth(createLocalAuth(''));
    const router = await openEditor('/editor?app=save');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    useEditorStore.getState().setPath('personal.fullName', 'Kept');

    await chooseFromMore(user, 'Open from the app');

    expect(open).toHaveBeenCalledExactlyOnceWith('/editor?app=open');
    await waitFor(() => {
      expect(router.state.location.href).toBe('/signin?redirect=%2Feditor%3Fapp%3Dopen');
    });
    await waitFor(async () => {
      expect(await storedName()).toBe('Kept');
    });
  });
});
