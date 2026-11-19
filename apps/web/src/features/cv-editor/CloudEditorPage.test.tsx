import { emptyState } from '@jmac/cv-engine';
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear, del, get, set } from 'idb-keyval';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { resetEditorStore } from './store';

const content = (fullName: string) => {
  const cv = emptyState('en');
  cv.personal.fullName = fullName;
  return cv;
};

const draftKey = (id: string) => `jmac:cv:draft:${id}`;

async function openCv(id: string) {
  await renderApp(`/editor/${id}`);
  return screen.findByRole('textbox', { name: 'CV name' }, { timeout: 10_000 });
}

describe('editor of a CV in the account', () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    resetEditorStore();
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    api = new FakeCvApi();
    server.use(...api.handlers());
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
    await waitFor(async () => {
      expect(await get(draftKey(cv.id))).toBeUndefined();
    });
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

  it('keeps unsaved edits as a draft and restores them', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Draft CV', content('Jane'));
    await openCv(cv.id);

    await user.type(screen.getByLabelText('Full name'), ' Unsaved');
    await waitFor(async () => {
      expect(await get(draftKey(cv.id))).toMatchObject({
        cv: { personal: { fullName: 'Jane Unsaved' } },
      });
    });

    resetEditorStore();
    document.body.innerHTML = '';
    await openCv(cv.id);

    expect(screen.getByLabelText('Full name')).toHaveValue('Jane Unsaved');
    expect(await screen.findByText('Restored changes you had not saved yet.')).toBeInTheDocument();
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument();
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

    await waitFor(async () => {
      expect(await get(draftKey(cv.id))).toBeDefined();
    });
    expect(await get('jmac:cv:current')).toMatchObject({ personal: { fullName: 'Guest' } });
  });
});
