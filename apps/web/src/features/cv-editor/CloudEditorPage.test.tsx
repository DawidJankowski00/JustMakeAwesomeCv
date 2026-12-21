import { emptyState } from '@jmac/cv-engine';
import { act, cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear, del, get, set } from 'idb-keyval';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { resetCloudEditor } from './cloudStore';
import { resetEditorStore } from './store';

const content = (fullName: string) => {
  const cv = emptyState('en');
  cv.personal.fullName = fullName;
  return cv;
};

const draftKey = (id: string) => `jmac:cv:draft:${id}`;

async function openCv(id: string) {
  const router = await renderApp(`/editor/${id}`);
  await screen.findByRole('textbox', { name: 'CV name' }, { timeout: 10_000 });
  return router;
}

/** Holds PUT requests until `release` is called, then lets the fake API answer them. */
function holdSaves() {
  let release: () => void = () => undefined;
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  server.use(
    http.put('*/api/v1/cvs/:id', async () => {
      await gate;
      return undefined;
    }),
  );
  return () => {
    release();
  };
}

// The first test also loads the lazy editor route, which is slow on a cold CI runner.
describe('editor of a CV in the account', { timeout: 20_000 }, () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    resetEditorStore();
    resetCloudEditor();
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    api = new FakeCvApi();
    // The home page, where some tests leave to, lists the offers too.
    server.use(...api.handlers(), ...new FakeOffersApi().handlers());
    fakeAuth();
  });

  it('loads the CV and saves changes as a new version with If-Match', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Backend CV', content('Jane'));
    await del(draftKey(cv.id));
    await openCv(cv.id);
    expect(screen.getByLabelText('Full name')).toHaveValue('Jane');
    const etag = `"${cv.rowVersion.toString(16).padStart(16, '0')}"`;

    await user.clear(screen.getByLabelText('Full name'));
    await user.type(screen.getByLabelText('Full name'), 'Jane Doe');
    await user.clear(screen.getByRole('textbox', { name: 'CV name' }));
    await user.type(screen.getByRole('textbox', { name: 'CV name' }), 'Backend CV 2026');
    expect(await screen.findByText('Unsaved changes')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Saved as version 2.')).toBeInTheDocument();
    expect(screen.getByText('Saved')).toBeInTheDocument();
    const put = api.requests.find((r) => r.method === 'PUT');
    expect(put?.headers.get('If-Match')).toBe(etag);
    expect(put?.body).toMatchObject({
      name: 'Backend CV 2026',
      content: { schemaVersion: 1, personal: { fullName: 'Jane Doe' } },
    });
    await waitFor(
      async () => {
        expect(await get(draftKey(cv.id))).toBeUndefined();
      },
      { timeout: 5_000 },
    );
  });

  it('saves with Ctrl+S', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Shortcut', content('Jane'));
    await openCv(cv.id);

    await user.type(screen.getByLabelText('Full name'), ' X');
    await user.keyboard('{Control>}s{/Control}');

    expect(await screen.findByText('Saved as version 2.')).toBeInTheDocument();
    expect(api.current(cv.id)?.content).toMatchObject({ personal: { fullName: 'Jane X' } });
  });

  it('keeps unsaved edits when the user leaves through the main menu', async () => {
    const user = userEvent.setup();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const cv = api.seed('Backend CV', content('Jane'));
    await openCv(cv.id);
    await user.type(screen.getByLabelText('Full name'), ' Unsaved');

    await user.click(screen.getByRole('link', { name: 'Home' }));

    await screen.findByRole('link', { name: 'Saved job offers' });
    expect(confirm).not.toHaveBeenCalled();
    expect(await get(draftKey(cv.id))).toMatchObject({
      cv: { personal: { fullName: 'Jane Unsaved' } },
    });
  });

  it('asks before leaving when this browser cannot keep the unsaved edits', async () => {
    const user = userEvent.setup();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const cv = api.seed('Backend CV', content('Jane'));
    const router = await openCv(cv.id);
    await user.type(screen.getByLabelText('Full name'), ' Unsaved');
    // A full or blocked browser storage.
    const put = vi.spyOn(IDBObjectStore.prototype, 'put').mockImplementation(() => {
      throw new DOMException('full', 'QuotaExceededError');
    });

    try {
      await user.click(screen.getByRole('link', { name: 'Home' }));
      await waitFor(() => {
        expect(confirm).toHaveBeenCalledWith('You have unsaved changes. Leave anyway?');
      });
      expect(router.state.location.pathname).toBe(`/editor/${cv.id}`);
      expect(screen.getByLabelText('Full name')).toHaveValue('Jane Unsaved');

      confirm.mockReturnValue(true);
      await user.click(screen.getByRole('link', { name: 'Home' }));
      await screen.findByRole('link', { name: 'Saved job offers' });
    } finally {
      put.mockRestore();
    }
  });

  it('keeps unsaved edits as a draft and restores them', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Draft CV', content('Jane'));
    await openCv(cv.id);

    await user.type(screen.getByLabelText('Full name'), ' Unsaved');
    await waitFor(
      async () => {
        expect(await get(draftKey(cv.id))).toMatchObject({
          cv: { personal: { fullName: 'Jane Unsaved' } },
        });
      },
      { timeout: 5_000 },
    );

    resetEditorStore();
    cleanup();
    await openCv(cv.id);

    expect(screen.getByLabelText('Full name')).toHaveValue('Jane Unsaved');
    expect(await screen.findByText('Restored changes you had not saved yet.')).toBeInTheDocument();
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument();
  });

  describe('unsaved edits of a CV that was changed elsewhere since', () => {
    const withSummary = (fullName: string, summary: string) => ({ ...content(fullName), summary });

    /** Types an edit, waits until this browser keeps it, and closes the page. */
    async function leaveUnsaved(user: ReturnType<typeof userEvent.setup>, id: string) {
      await openCv(id);
      await user.type(screen.getByLabelText('Full name'), ' Mine');
      await waitFor(async () => {
        expect(await get(draftKey(id))).toMatchObject({
          cv: { personal: { fullName: 'Jane Mine' } },
        });
      });
      closePage();
    }

    function closePage() {
      cleanup();
      resetEditorStore();
      resetCloudEditor();
    }

    it('are joined with a change of another place', async () => {
      const user = userEvent.setup();
      const cv = api.seed('Shared CV', withSummary('Jane', 'Old summary'));
      await leaveUnsaved(user, cv.id);
      api.changeElsewhere(cv.id, withSummary('Jane', 'New summary'), 'Renamed');
      await openCv(cv.id);

      expect(screen.getByLabelText('Full name')).toHaveValue('Jane Mine');
      expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue('New summary');
      expect(screen.getByRole('textbox', { name: 'CV name' })).toHaveValue('Renamed');
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
      expect(screen.getByText('Unsaved changes')).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: 'Save' }));
      expect(await screen.findByText('Saved as version 3.')).toBeInTheDocument();
      expect(api.current(cv.id)?.content).toMatchObject({
        personal: { fullName: 'Jane Mine' },
        summary: 'New summary',
      });
    });

    it('open the question when the same place was changed, also after another reload', async () => {
      const user = userEvent.setup();
      const cv = api.seed('Shared CV', content('Jane'));
      await leaveUnsaved(user, cv.id);
      api.changeElsewhere(cv.id, content('Latest'));

      for (let reload = 0; reload < 2; reload++) {
        await openCv(cv.id);
        expect(await screen.findByRole('alertdialog')).toBeInTheDocument();
        expect(screen.getByLabelText('Full name')).toHaveValue('Jane Mine');
        expect(api.current(cv.id)?.content).toMatchObject({ personal: { fullName: 'Latest' } });
        closePage();
      }

      await openCv(cv.id);
      await user.click(
        await screen.findByRole('button', { name: 'Discard mine and load the latest' }),
      );
      await waitFor(() => {
        expect(screen.getByLabelText('Full name')).toHaveValue('Latest');
      });
      expect(await get(draftKey(cv.id))).toBeUndefined();
    });

    it('are asked about again when the page is reloaded while the question of a save is open', async () => {
      const user = userEvent.setup();
      const cv = api.seed('Shared CV', content('Jane'));
      await openCv(cv.id);
      api.changeElsewhere(cv.id, content('Latest'));
      await user.type(screen.getByLabelText('Full name'), ' Mine');
      await user.click(screen.getByRole('button', { name: 'Save' }));
      await screen.findByRole('alertdialog');
      await waitFor(async () => {
        expect(await get(draftKey(cv.id))).toMatchObject({
          cv: { personal: { fullName: 'Jane Mine' } },
        });
      });
      closePage();

      await openCv(cv.id);
      await screen.findByRole('alertdialog');
      await user.click(screen.getByRole('button', { name: 'Save mine as a new version' }));
      expect(await screen.findByText('Saved as version 3.')).toBeInTheDocument();
      expect(api.current(cv.id)?.content).toMatchObject({ personal: { fullName: 'Jane Mine' } });
    });

    it('made while a save was running do not meet that save as a change from elsewhere', async () => {
      const user = userEvent.setup();
      const cv = api.seed('My CV', content('Jane'));
      await openCv(cv.id);
      const release = holdSaves();
      await user.type(screen.getByLabelText('Full name'), ' Mine');
      await user.click(screen.getByRole('button', { name: 'Save' }));
      await user.type(screen.getByLabelText('Full name'), ' more');
      await waitFor(async () => {
        expect(await get(draftKey(cv.id))).toMatchObject({
          cv: { personal: { fullName: 'Jane Mine more' } },
        });
      });
      release();
      await screen.findByText('Saved as version 2.');
      await waitFor(async () => {
        expect(await get(draftKey(cv.id))).toMatchObject({ base: { versionNo: 2 } });
      });

      // The browser is closed at once: nothing runs that could write the draft again.
      const draft: unknown = await get(draftKey(cv.id));
      closePage();
      await set(draftKey(cv.id), draft);
      await openCv(cv.id);

      expect(screen.getByLabelText('Full name')).toHaveValue('Jane Mine more');
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });

    it('kept by an older version of the app still open', async () => {
      const cv = api.seed('Old draft', content('Jane'));
      await set(draftKey(cv.id), { name: 'Old draft', cv: content('Jane from before') });
      await openCv(cv.id);

      expect(screen.getByLabelText('Full name')).toHaveValue('Jane from before');
      expect(screen.getByText('Unsaved changes')).toBeInTheDocument();
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });

    it('that are already in the newer version leave nothing unsaved', async () => {
      const user = userEvent.setup();
      const cv = api.seed('Shared CV', content('Jane'));
      await leaveUnsaved(user, cv.id);
      api.changeElsewhere(cv.id, withSummary('Jane Mine', 'And more'));
      await openCv(cv.id);

      expect(screen.getByText('Saved')).toBeInTheDocument();
      expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue('And more');
      expect(screen.queryByText('Restored changes you had not saved yet.')).not.toBeInTheDocument();
    });
  });

  it('lets the user keep their version when the CV was changed elsewhere', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Shared CV', content('Jane'));
    await openCv(cv.id);
    api.changeElsewhere(cv.id, content('Changed on laptop'));

    await user.type(screen.getByLabelText('Full name'), ' Mine');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    const dialog = await screen.findByRole('alertdialog');
    expect(dialog).toHaveTextContent('changed in another window or on another device');
    await user.click(screen.getByRole('button', { name: 'Save mine as a new version' }));

    expect(await screen.findByText('Saved as version 3.')).toBeInTheDocument();
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(api.current(cv.id)?.content).toMatchObject({ personal: { fullName: 'Jane Mine' } });
    expect(
      api.requests
        .filter((r) => r.method === 'PUT')
        .at(-1)
        ?.headers.has('If-Match'),
    ).toBe(false);
  });

  it('can discard local edits and load the latest version after a conflict', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Shared CV', content('Jane'));
    await openCv(cv.id);
    api.changeElsewhere(cv.id, content('Latest'));

    await user.type(screen.getByLabelText('Full name'), ' Mine');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await user.click(
      await screen.findByRole('button', { name: 'Discard mine and load the latest' }),
    );

    await waitFor(() => {
      expect(screen.getByLabelText('Full name')).toHaveValue('Latest');
    });
    expect(screen.getByText('Saved')).toBeInTheDocument();
    expect(await get(draftKey(cv.id))).toBeUndefined();
  });

  it('explains when the CV does not exist', async () => {
    await renderApp('/editor/missing');

    expect(
      await screen.findByRole('heading', { name: 'Could not open this CV.' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent('This CV no longer exists.');
  });

  it('does not touch the CV kept in this browser', async () => {
    const user = userEvent.setup();
    await set('jmac:cv:current', content('Guest'));
    const cv = api.seed('Cloud', content('Cloud person'));
    await openCv(cv.id);

    await user.type(screen.getByLabelText('Full name'), ' edited');

    await waitFor(
      async () => {
        expect(await get(draftKey(cv.id))).toBeDefined();
      },
      { timeout: 5_000 },
    );
    expect(await get('jmac:cv:current')).toMatchObject({ personal: { fullName: 'Guest' } });
  });

  it('keeps the state of another CV opened while a save is still running', async () => {
    const user = userEvent.setup();
    const first = api.seed('First CV', content('Ann'));
    const second = api.seed('Second CV', content('Bob'));
    const release = holdSaves();
    const router = await openCv(first.id);

    await user.type(screen.getByLabelText('Full name'), ' Edited');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await act(() => router.navigate({ to: '/editor/$cvId', params: { cvId: second.id } }));
    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: 'CV name' })).toHaveValue('Second CV');
    });
    release();

    await waitFor(() => {
      expect(api.current(first.id)?.versionNo).toBe(2);
    });
    expect(screen.getByRole('textbox', { name: 'CV name' })).toHaveValue('Second CV');
    expect(screen.getByLabelText('Full name')).toHaveValue('Bob');
    // The first CV's save is not reported on the second CV.
    await act(() => new Promise((resolve) => setTimeout(resolve, 50)));
    expect(screen.queryByText('Saved as version 2.')).not.toBeInTheDocument();

    // The second CV still saves with its own ETag (no 412) and its own name.
    const etag = `"${second.rowVersion.toString(16).padStart(16, '0')}"`;
    await user.type(screen.getByLabelText('Full name'), ' Two');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Saved as version 2.')).toBeInTheDocument();
    const put = api.requests.filter((r) => r.method === 'PUT').at(-1);
    expect(put?.headers.get('If-Match')).toBe(etag);
    expect(put?.body).toMatchObject({ name: 'Second CV' });
  });

  it('keeps a name typed while the save was running', async () => {
    const user = userEvent.setup();
    const cv = api.seed('V0', content('Jane'));
    const release = holdSaves();
    await openCv(cv.id);
    const name = screen.getByRole('textbox', { name: 'CV name' });

    await user.clear(name);
    await user.type(name, 'V1');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await user.clear(name);
    await user.type(name, 'V2');
    release();

    expect(await screen.findByText('Saved as version 2.')).toBeInTheDocument();
    expect(name).toHaveValue('V2');
    expect(api.cvs.get(cv.id)?.name).toBe('V1');
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument();
  });

  it('goes to the sign-in page when the API rejects the session, keeping the edits', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Session CV', content('Jane'));
    await openCv(cv.id);
    server.use(http.put('*/api/v1/cvs/:id', () => new HttpResponse(null, { status: 401 })));

    await user.type(screen.getByLabelText('Full name'), ' Kept');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Your session has ended. Sign in again.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Sign in' })).toBeInTheDocument();
    await waitFor(
      async () => {
        expect(await get(draftKey(cv.id))).toMatchObject({
          cv: { personal: { fullName: 'Jane Kept' } },
        });
      },
      { timeout: 5_000 },
    );
  });
});
