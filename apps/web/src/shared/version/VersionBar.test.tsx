import { emptyState, toDocument } from '@jmac/cv-engine';
import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear, get } from 'idb-keyval';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { resetCloudEditor } from '../../features/cv-editor/cloudStore';
import { resetEditorStore, STORAGE_KEYS } from '../../features/cv-editor/store';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { platform, resetAppVersion, useAppVersion } from './appVersion';

const OLD = '/assets/main-old.js';
const NEW = '/assets/main-new.js';

/** What the server answers: the entry script of its version, or null when it does not answer. */
let served: string | null;
let checks: number;

const look = async () => {
  const before = checks;
  act(() => {
    window.dispatchEvent(new Event('focus'));
  });
  await waitFor(() => {
    expect(checks).toBeGreaterThan(before);
  });
};

describe('a new version while the page is open', { timeout: 20_000 }, () => {
  let cvs: FakeCvApi;
  const reload = vi.fn();

  beforeEach(async () => {
    resetAppVersion();
    resetEditorStore();
    resetCloudEditor();
    sessionStorage.clear();
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    served = OLD;
    checks = 0;
    vi.spyOn(platform, 'runningEntry').mockReturnValue(OLD);
    reload.mockClear();
    vi.spyOn(platform, 'reload').mockImplementation(reload);
    cvs = new FakeCvApi();
    server.use(
      ...cvs.handlers(),
      ...new FakeOffersApi().handlers(),
      http.get('*/index.html', () => {
        checks++;
        return served === null
          ? HttpResponse.error()
          : HttpResponse.html(`<html><script type="module" src="${served}"></script></html>`);
      }),
    );
    fakeAuth();
  });

  afterEach(() => {
    resetAppVersion();
  });

  it('says nothing while the server has the same version', async () => {
    await renderApp('/cvs');
    await look();

    await waitFor(() => {
      expect(useAppVersion.getState().ready).toBeNull();
    });
    expect(screen.queryByText('A new version is ready.')).not.toBeInTheDocument();
    expect(reload).not.toHaveBeenCalled();
  });

  it('refreshes by itself once when nothing was changed on the page, never in a loop', async () => {
    await renderApp('/cvs');
    served = NEW;
    await look();
    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(1);
    });

    // The page came back with the old version: from now on only the button refreshes.
    act(() => {
      resetAppVersion();
    });
    await look();
    expect(await screen.findByText('A new version is ready.')).toBeVisible();
    expect(reload).toHaveBeenCalledTimes(1);

    await userEvent.click(screen.getByRole('button', { name: 'Refresh' }));
    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(2);
    });
  });

  it('asks before a refresh that would lose what was typed in a form', async () => {
    const user = userEvent.setup();
    await renderApp('/offers/new');
    await user.type(
      await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 }),
      'Dev',
    );
    served = NEW;
    await look();

    const button = await screen.findByRole('button', { name: 'Refresh' });
    expect(reload).not.toHaveBeenCalled();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    await user.click(button);
    await waitFor(() => {
      expect(confirm).toHaveBeenCalledTimes(1);
    });
    expect(reload).not.toHaveBeenCalled();

    confirm.mockReturnValue(true);
    await user.click(button);
    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(1);
    });
  });

  it('asks also about what was typed while the new version was being prepared', async () => {
    const user = userEvent.setup();
    sessionStorage.setItem('jmac:refreshedTo', NEW);
    let prepared: (() => void) | undefined;
    vi.spyOn(platform, 'updateWorker').mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          prepared = resolve;
        }),
    );
    await renderApp('/offers/new');
    const position = await screen.findByLabelText(/Position/, undefined, { timeout: 10_000 });
    served = NEW;
    await look();

    await user.click(await screen.findByRole('button', { name: 'Refresh' }));
    expect(await screen.findByRole('button', { name: 'Refreshing…' })).toBeDisabled();
    await user.type(position, 'Dev');
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    act(() => {
      prepared?.();
    });

    await waitFor(() => {
      expect(confirm).toHaveBeenCalledTimes(1);
    });
    expect(reload).not.toHaveBeenCalled();
    expect(position).toHaveValue('Dev');
    expect(await screen.findByRole('button', { name: 'Refresh' })).toBeEnabled();
  });

  it('keeps the unsaved changes of a CV and does not ask about them', async () => {
    const user = userEvent.setup();
    const cv = cvs.seed('My CV', toDocument(emptyState('en')));
    await renderApp(`/editor/${cv.id}`);
    await user.type(
      await screen.findByLabelText('Full name', undefined, { timeout: 10_000 }),
      'Jo',
    );
    served = NEW;
    await look();

    const button = await screen.findByRole('button', { name: 'Refresh' });
    expect(reload).not.toHaveBeenCalled();
    const confirm = vi.spyOn(window, 'confirm');
    await user.click(button);
    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(1);
    });
    expect(confirm).not.toHaveBeenCalled();
    expect(await get(`jmac:cv:draft:${cv.id}`)).toMatchObject({
      cv: { personal: { fullName: 'Jo' } },
    });
  });

  it('stores the last edit of a guest CV before the page is loaded again', async () => {
    const user = userEvent.setup();
    sessionStorage.setItem('jmac:refreshedTo', NEW);
    fakeAuth(null);
    await renderApp('/editor');
    const name = await screen.findByLabelText('Full name', undefined, { timeout: 10_000 });
    served = NEW;
    await look();
    const button = await screen.findByRole('button', { name: 'Refresh' });
    let stored: Promise<unknown> | undefined;
    reload.mockImplementationOnce(() => {
      stored = get(STORAGE_KEYS.current);
    });

    await user.type(name, 'Jo');
    await user.click(button);

    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(1);
    });
    expect(await stored).toMatchObject({ personal: { fullName: 'Jo' } });
  });

  it('does not refresh by itself while a window of the creator is being filled in', async () => {
    const user = userEvent.setup();
    await renderApp('/editor?app=save');
    const dialog = await screen.findByRole('dialog', undefined, { timeout: 10_000 });
    await user.type(within(dialog).getByRole('textbox', { name: 'CV name' }), ' for Acme');
    served = NEW;
    await look();

    expect(await screen.findByText('A new version is ready.')).toBeVisible();
    expect(reload).not.toHaveBeenCalled();
  });

  it('looks for a new version when a part of the app is missing', async () => {
    await renderApp('/cvs');
    served = NEW;
    act(() => {
      window.dispatchEvent(new Event('vite:preloadError'));
    });

    await waitFor(() => {
      expect(reload).toHaveBeenCalledTimes(1);
    });
  });

  it('says that the app does not answer, connects again by itself and repeats what failed', async () => {
    let down = true;
    server.use(
      http.get('*/api/v1/cvs', () => (down ? HttpResponse.error() : HttpResponse.json([]))),
    );
    served = null;
    await renderApp('/cvs');

    expect(await screen.findByText(/^The app is not answering\./)).toBeVisible();

    down = false;
    served = OLD;
    await waitFor(
      () => {
        expect(screen.queryByText(/^The app is not answering\./)).not.toBeInTheDocument();
      },
      { timeout: 6_000 },
    );
    expect(await screen.findByRole('heading', { name: 'Main CVs' })).toBeVisible();
    expect(reload).not.toHaveBeenCalled();
  });

  it('does not bother a guest when the app does not answer', async () => {
    fakeAuth(null);
    served = null;
    await renderApp('/');
    await look();

    expect(useAppVersion.getState().unreachable).toBe(false);
  });
});
