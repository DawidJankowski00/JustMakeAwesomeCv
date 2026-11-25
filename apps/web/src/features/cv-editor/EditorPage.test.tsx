import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { get, set } from 'idb-keyval';
import i18n from '../../i18n';
import { resetAuth } from '../../shared/auth';
import * as desktopApp from '../../shared/auth/desktopApp';
import { createLocalAuth } from '../../shared/auth/localAuth';
import { fakeAuth } from '../../test/auth';
import { renderApp } from '../../test-utils';
import {
  clearStorage,
  resetEditorStore,
  STORAGE_KEYS,
  useEditorStore,
  type FieldPath,
} from './store';

// IndexedDB can fail (private mode, full disk): tests switch the failure on through this flag.
const storage = vi.hoisted(() => ({ failing: false }));
vi.mock('idb-keyval', async (importOriginal) => {
  const actual = await importOriginal<typeof import('idb-keyval')>();
  const guard =
    <A extends unknown[], R>(fn: (...args: A) => Promise<R>) =>
    (...args: A) =>
      storage.failing ? Promise.reject(new Error('QuotaExceededError')) : fn(...args);
  return { ...actual, get: guard(actual.get), set: guard(actual.set) };
});

const cv = () => useEditorStore.getState().cv;

async function openEditor() {
  await renderApp('/editor');
  await screen.findByRole('button', { name: 'Download PDF' }, { timeout: 10_000 });
}

describe('EditorPage sign-in button', () => {
  beforeEach(async () => {
    resetEditorStore();
    await clearStorage();
    localStorage.clear();
    await i18n.changeLanguage('en');
  });

  it('opens the desktop app in the local edition and shows what happens on the sign-in page', async () => {
    const open = vi.spyOn(desktopApp, 'openDesktopApp').mockImplementation(() => undefined);
    resetAuth(createLocalAuth(''));
    await openEditor();

    await userEvent.click(screen.getByRole('link', { name: 'Sign in to keep CVs in the app' }));

    expect(open).toHaveBeenCalledExactlyOnceWith('/cvs');
    expect(
      await screen.findByRole('heading', { name: 'Sign in through the desktop app' }),
    ).toBeInTheDocument();
  });

  it('opens no app elsewhere', async () => {
    const open = vi.spyOn(desktopApp, 'openDesktopApp').mockImplementation(() => undefined);
    fakeAuth(null);
    await openEditor();

    await userEvent.click(screen.getByRole('link', { name: 'Sign in to keep CVs in the app' }));

    expect(open).not.toHaveBeenCalled();
  });
});

describe('EditorPage (guest mode)', () => {
  beforeEach(async () => {
    storage.failing = false;
    resetEditorStore();
    await clearStorage();
    localStorage.clear();
    await i18n.changeLanguage('en');
    useEditorStore.getState().updateSettings({ lang: 'en' });
    vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  it('edits personal details and persists them in IndexedDB', async () => {
    const user = userEvent.setup();
    await openEditor();

    await user.type(screen.getByLabelText('Full name'), 'Jane Doe');

    expect(cv().personal.fullName).toBe('Jane Doe');
    await waitFor(async () => {
      expect(await get(STORAGE_KEYS.current)).toMatchObject({ personal: { fullName: 'Jane Doe' } });
    });
  });

  it('restores the saved CV and migrates data from the original CVMaker keys', async () => {
    localStorage.setItem(
      STORAGE_KEYS.legacyCurrent,
      JSON.stringify({
        personal: { fullName: 'From CVMaker' },
        settings: { lang: 'en', template: 'ats' },
      }),
    );
    await openEditor();

    expect(screen.getByLabelText('Full name')).toHaveValue('From CVMaker');
    expect(cv().settings.template).toBe('ats');
  });

  it('prefers data already stored by this app over legacy data', async () => {
    await set(STORAGE_KEYS.current, { personal: { fullName: 'Stored' }, settings: { lang: 'en' } });
    localStorage.setItem(
      STORAGE_KEYS.legacyCurrent,
      JSON.stringify({ personal: { fullName: 'Legacy' } }),
    );
    await openEditor();

    expect(screen.getByLabelText('Full name')).toHaveValue('Stored');
  });

  it('loads the sample, switches template and language', async () => {
    const user = userEvent.setup();
    await openEditor();

    await user.click(screen.getByRole('button', { name: 'Load example' }));
    await user.click(screen.getByRole('radio', { name: 'Terminal' }));
    await user.click(screen.getByRole('button', { name: 'PL' }));

    expect(cv().personal.fullName).toBe('Alex Morgan');
    expect(cv().settings.template).toBe('terminal');
    expect(await screen.findByRole('button', { name: 'Pobierz PDF' })).toBeInTheDocument();
    expect(cv().settings.lang).toBe('pl');
  });

  it('adds, moves and removes list entries', async () => {
    const user = userEvent.setup();
    await openEditor();

    const role = (entry: string) =>
      within(screen.getByRole('group', { name: entry })).getByLabelText('Job title');
    await user.type(role('Position 1'), 'First');
    await user.click(screen.getByRole('button', { name: '+ Add position' }));
    await user.type(role('Position 2'), 'Second');
    await user.click(screen.getByRole('button', { name: 'Move up: Position 2' }));

    expect(cv().experience.map((item) => item.role)).toEqual(['Second', 'First']);

    await user.click(screen.getByRole('button', { name: 'Remove: Position 1' }));
    expect(cv().experience.map((item) => item.role)).toEqual(['First']);
  });

  it('merges a tech stack preset into the skills', async () => {
    const user = userEvent.setup();
    await openEditor();

    await user.click(screen.getByRole('button', { name: '.NET · C#' }));

    expect(cv().skills).toContain('Languages: C#, SQL');
    expect(screen.getAllByRole('status').some((el) => el.textContent.includes('.NET · C#'))).toBe(
      true,
    );
  });

  it('imports a CVMaker JSON file and rejects invalid files', async () => {
    const user = userEvent.setup();
    const alert = vi.spyOn(window, 'alert').mockImplementation(() => undefined);
    await openEditor();
    const input = screen.getByLabelText('Import JSON');

    await user.upload(
      input,
      new File(
        [JSON.stringify({ personal: { fullName: 'Imported' }, experience: [{ role: 'Dev' }] })],
        'cv.json',
        { type: 'application/json' },
      ),
    );
    await waitFor(() => {
      expect(cv().personal.fullName).toBe('Imported');
    });

    await user.upload(input, new File(['{ not json'], 'broken.json', { type: 'application/json' }));
    await waitFor(() => {
      expect(alert).toHaveBeenCalledWith('That file is not a valid CVMaker JSON export.');
    });
    expect(cv().personal.fullName).toBe('Imported');
  });

  it('exports the CV with the schema version', async () => {
    const user = userEvent.setup();
    const createObjectURL = vi.spyOn(URL, 'createObjectURL');
    await openEditor();
    await user.type(screen.getByLabelText('Full name'), 'Jane Doe');

    await user.click(screen.getByRole('button', { name: 'Export JSON' }));

    const blob = createObjectURL.mock.calls[0]?.[0] as Blob;
    const exported = JSON.parse(await blob.text()) as {
      schemaVersion: number;
      personal: { fullName: string };
    };
    expect(exported.schemaVersion).toBe(1);
    expect(exported.personal.fullName).toBe('Jane Doe');
  });

  it('saves, loads and deletes CVs in the browser', async () => {
    const user = userEvent.setup();
    await openEditor();
    await user.type(screen.getByLabelText('Full name'), 'Version A');

    await user.click(screen.getByRole('button', { name: /Saved CVs/ }));
    const dialog = screen.getByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: 'Save current' }));
    await user.click(within(dialog).getByRole('button', { name: 'Close' }));

    await user.clear(screen.getByLabelText('Full name'));
    await user.type(screen.getByLabelText('Full name'), 'Version B');
    await user.click(screen.getByRole('button', { name: /Saved CVs/ }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Load' }));

    expect(cv().personal.fullName).toBe('Version A');
    await waitFor(async () => {
      expect(await get(STORAGE_KEYS.saved)).toHaveLength(1);
    });

    await user.click(screen.getByRole('button', { name: /Saved CVs/ }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: /Delete/ }));
    expect(useEditorStore.getState().saved).toHaveLength(0);
  });

  it('writes a pending change at once when the user leaves the editor', async () => {
    const user = userEvent.setup();
    await openEditor();

    await user.type(screen.getByLabelText('Full name'), 'Quick');
    await user.click(screen.getByRole('link', { name: /^JustMakeAwsomeCv/ }));

    await screen.findByRole('link', { name: 'Create your CV' });
    expect(await get(STORAGE_KEYS.current)).toMatchObject({ personal: { fullName: 'Quick' } });
  });

  it('writes a pending change at once when the page is hidden', async () => {
    const user = userEvent.setup();
    await openEditor();
    await user.type(screen.getByLabelText('Full name'), 'Hidden');

    window.dispatchEvent(new Event('pagehide'));

    await waitFor(async () => {
      expect(await get(STORAGE_KEYS.current)).toMatchObject({ personal: { fullName: 'Hidden' } });
    });
  });

  it('keeps working and tells the user when the browser storage fails', async () => {
    const user = userEvent.setup();
    storage.failing = true;
    await openEditor();

    expect(
      await screen.findByText('Could not save in this browser (storage full or blocked).'),
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText('Full name'), 'Still editable');
    expect(cv().personal.fullName).toBe('Still editable');
  });

  it('sets only form fields by path', () => {
    const { setPath } = useEditorStore.getState();
    const before = cv();

    for (const path of [
      '__proto__.polluted',
      'constructor.prototype.polluted',
      'settings.accent',
    ]) {
      setPath(path as FieldPath, 'x');
    }

    expect(({} as Record<string, unknown>).polluted).toBeUndefined();
    expect(cv()).toEqual(before);

    setPath('personal.fullName', 'Jane');
    setPath('extra.disability', true);
    expect(cv().personal.fullName).toBe('Jane');
    expect(cv().extra.disability).toBe(true);
  });

  it('shows the hidden preview when printing on a narrow screen', async () => {
    const user = userEvent.setup();
    await openEditor();

    await user.click(screen.getByRole('button', { name: 'Download PDF' }));

    expect(screen.getByRole('button', { name: /Edit/ })).toBeInTheDocument();
  });
});
