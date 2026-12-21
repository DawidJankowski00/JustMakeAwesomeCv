import { emptyState, type CvState } from '@jmac/cv-engine';
import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear, get } from 'idb-keyval';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { resetCloudEditor } from './cloudStore';
import {
  defaultLiveSyncTiming,
  liveSyncTiming,
  nextPollDelay,
  resetLiveSyncTiming,
} from './liveSync';
import { mergeCvVersions } from './mergeCv';
import { resetEditorStore } from './store';

const makeCv = (patch: {
  fullName?: string;
  summary?: string;
  skills?: string;
  experience?: CvState['experience'];
}): CvState => {
  const cv = emptyState('en');
  if (patch.fullName !== undefined) {
    cv.personal.fullName = patch.fullName;
  }
  if (patch.summary !== undefined) {
    cv.summary = patch.summary;
  }
  if (patch.skills !== undefined) {
    cv.skills = patch.skills;
  }
  if (patch.experience !== undefined) {
    cv.experience = patch.experience;
  }
  return cv;
};

const draftKey = (id: string) => `jmac:cv:draft:${id}`;

async function openCv(id: string) {
  const router = await renderApp(`/editor/${id}`);
  await screen.findByRole('textbox', { name: 'CV name' }, { timeout: 10_000 });
  return router;
}

function setVisibility(state: 'visible' | 'hidden') {
  Object.defineProperty(document, 'visibilityState', {
    configurable: true,
    get: () => state,
  });
  document.dispatchEvent(new Event('visibilitychange'));
}

describe('live sync timing and three-way merge', () => {
  it('polls every 2 seconds when online and backs off when offline or failing', () => {
    expect(defaultLiveSyncTiming.pollMs).toBe(2_000);
    expect(nextPollDelay(0, true, defaultLiveSyncTiming)).toBe(2_000);
    expect(nextPollDelay(0, false, defaultLiveSyncTiming)).toBe(5_000);
    expect(nextPollDelay(1, true, defaultLiveSyncTiming)).toBe(5_000);
    expect(nextPollDelay(2, true, defaultLiveSyncTiming)).toBe(10_000);
    expect(nextPollDelay(3, true, defaultLiveSyncTiming)).toBe(20_000);
    expect(nextPollDelay(4, true, defaultLiveSyncTiming)).toBe(30_000);
    expect(nextPollDelay(10, true, defaultLiveSyncTiming)).toBe(30_000);
  });

  it('merges non-conflicting fields inside list entries and flags same-field conflicts', () => {
    const base = makeCv({
      experience: [{ company: 'Acme', role: 'Dev', description: 'Old' }],
    });
    const local = makeCv({
      experience: [{ company: 'Acme', role: 'Senior Dev', description: 'Old' }],
    });
    const remote = makeCv({
      experience: [{ company: 'Acme', role: 'Dev', description: 'New' }],
    });

    const merged = mergeCvVersions(
      { cv: base, name: 'CV' },
      { cv: local, name: 'CV' },
      { cv: remote, name: 'CV' },
    );
    expect(merged.conflict).toBe(false);
    if (!merged.conflict) {
      expect(merged.cv.experience[0]).toMatchObject({
        company: 'Acme',
        role: 'Senior Dev',
        description: 'New',
      });
    }

    const conflicting = mergeCvVersions(
      { cv: base, name: 'CV' },
      { cv: local, name: 'CV' },
      {
        cv: makeCv({ experience: [{ company: 'Acme', role: 'Lead Dev', description: 'Old' }] }),
        name: 'CV',
      },
    );
    expect(conflicting.conflict).toBe(true);
  });

  it('reports a conflict when one side moves, swaps, or replaces list entries while the other edits them', () => {
    const base = makeCv({
      experience: [
        { company: 'Acme', role: 'Dev', location: '' },
        { company: 'Beta', role: 'QA', location: '' },
      ],
    });

    // Move elsewhere while user edits Acme locally.
    const moveElsewhere = mergeCvVersions(
      { cv: base, name: 'CV' },
      {
        cv: makeCv({
          experience: [
            { company: 'Acme', role: 'Dev', location: 'Krakow' },
            { company: 'Beta', role: 'QA', location: '' },
          ],
        }),
        name: 'CV',
      },
      {
        cv: makeCv({
          experience: [
            { company: 'Beta', role: 'QA', location: '' },
            { company: 'Acme', role: 'Dev', location: '' },
          ],
        }),
        name: 'CV',
      },
    );
    expect(moveElsewhere.conflict).toBe(true);

    // Move here (swap) while remote edits Acme.
    const moveHere = mergeCvVersions(
      { cv: base, name: 'CV' },
      {
        cv: makeCv({
          experience: [
            { company: 'Beta', role: 'QA', location: '' },
            { company: 'Acme', role: 'Dev', location: '' },
          ],
        }),
        name: 'CV',
      },
      {
        cv: makeCv({
          experience: [
            { company: 'Acme', role: 'Dev', location: 'Krakow' },
            { company: 'Beta', role: 'QA', location: '' },
          ],
        }),
        name: 'CV',
      },
    );
    expect(moveHere.conflict).toBe(true);

    // Remove Acme and add Gamma elsewhere (same length) while user edits Acme locally.
    const removeAndAddElsewhere = mergeCvVersions(
      { cv: base, name: 'CV' },
      {
        cv: makeCv({
          experience: [
            { company: 'Acme', role: 'Dev', location: 'Krakow' },
            { company: 'Beta', role: 'QA', location: '' },
          ],
        }),
        name: 'CV',
      },
      {
        cv: makeCv({
          experience: [
            { company: 'Beta', role: 'QA', location: '' },
            { company: 'Gamma', role: 'Ops', location: '' },
          ],
        }),
        name: 'CV',
      },
    );
    expect(removeAndAddElsewhere.conflict).toBe(true);
  });

  it('merges an entry appended locally when another existing entry is edited elsewhere', () => {
    const base = makeCv({
      experience: [{ company: 'Acme', role: 'Dev', description: 'Old' }],
    });
    const local = makeCv({
      experience: [
        { company: 'Acme', role: 'Dev', description: 'Old' },
        { company: 'Beta', role: 'QA', description: 'New local entry' },
      ],
    });
    const remote = makeCv({
      experience: [{ company: 'Acme', role: 'Dev', description: 'Updated elsewhere' }],
    });

    const merged = mergeCvVersions(
      { cv: base, name: 'CV' },
      { cv: local, name: 'CV' },
      { cv: remote, name: 'CV' },
    );
    expect(merged.conflict).toBe(false);
    if (!merged.conflict) {
      expect(merged.cv.experience).toEqual([
        { company: 'Acme', role: 'Dev', description: 'Updated elsewhere' },
        { company: 'Beta', role: 'QA', description: 'New local entry' },
      ]);
    }
  });
});

describe('live sync in the CV editor', { timeout: 20_000 }, () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    resetEditorStore();
    resetCloudEditor();
    resetLiveSyncTiming();
    liveSyncTiming.pollMs = 40;
    liveSyncTiming.backoffMs = [2_000, 4_000, 8_000];
    setVisibility('visible');
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    api = new FakeCvApi();
    server.use(...api.handlers(), ...new FakeOffersApi().handlers());
    fakeAuth();
  });

  afterEach(() => {
    resetLiveSyncTiming();
    setVisibility('visible');
  });

  it('applies a remote version when there are no unsaved edits, keeping open sections and focus', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Backend CV', makeCv({ fullName: 'Jane', summary: 'Old summary' }));
    await openCv(cv.id);

    // Open an optional collapsed section (Interests) and focus the Full name field.
    const interestsToggle = screen.getByRole('button', { name: /Interests/i });
    expect(interestsToggle).toHaveAttribute('aria-expanded', 'false');
    await user.click(interestsToggle);
    expect(interestsToggle).toHaveAttribute('aria-expanded', 'true');
    const fullName = screen.getByLabelText('Full name');
    fullName.focus();
    expect(document.activeElement).toBe(fullName);

    // Wait for at least one 304 conditional poll with If-None-Match.
    await waitFor(() => {
      const conditionalGet = api.requests.find(
        (r) =>
          r.method === 'GET' && r.path === `/api/v1/cvs/${cv.id}` && r.headers.has('If-None-Match'),
      );
      expect(conditionalGet).toBeDefined();
    });

    // Another client saves a newer version.
    api.changeElsewhere(cv.id, makeCv({ fullName: 'Jane', summary: 'Updated by assistant' }));

    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue(
        'Updated by assistant',
      );
    });
    // Focus and open section stayed, status remains Saved, and screen reader status announces the change.
    expect(document.activeElement).toBe(fullName);
    expect(interestsToggle).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByText('Saved')).toBeInTheDocument();
    expect(await screen.findByText(/Updated from elsewhere:.*Summary/i)).toBeInTheDocument();

    // Next save uses the updated ETag (no 412 conflict).
    await user.type(fullName, ' Doe');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Saved as version 3.')).toBeInTheDocument();
  });

  it('merges remote edits in another place while keeping local unsaved edits, draft and ETag', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Backend CV', makeCv({ fullName: 'Jane', summary: 'Old summary' }));
    await openCv(cv.id);

    // User edits Full name (unsaved).
    await user.type(screen.getByLabelText('Full name'), ' Local');
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument();

    // Elsewhere only Summary changes.
    api.changeElsewhere(cv.id, makeCv({ fullName: 'Jane', summary: 'Remote summary' }));

    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue(
        'Remote summary',
      );
    });
    // User's own edit stays unsaved and the browser draft has both changes.
    expect(screen.getByLabelText('Full name')).toHaveValue('Jane Local');
    expect(screen.getByText('Unsaved changes')).toBeInTheDocument();
    await waitFor(async () => {
      expect(await get(draftKey(cv.id))).toMatchObject({
        cv: { personal: { fullName: 'Jane Local' }, summary: 'Remote summary' },
      });
    });

    // Saving uses the new ETag and succeeds without conflict.
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Saved as version 3.')).toBeInTheDocument();
    expect(api.current(cv.id)?.content).toMatchObject({
      personal: { fullName: 'Jane Local' },
      summary: 'Remote summary',
    });
  });

  it('opens the conflict dialog when the same place was edited both locally and elsewhere', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Shared CV', makeCv({ fullName: 'Jane' }));
    await openCv(cv.id);

    await user.type(screen.getByLabelText('Full name'), ' Mine');
    api.changeElsewhere(cv.id, makeCv({ fullName: 'Jane Elsewhere' }));

    const dialog = await screen.findByRole('alertdialog');
    expect(dialog).toHaveTextContent('changed in another window or on another device');
    // Local text was not overwritten.
    expect(screen.getByLabelText('Full name')).toHaveValue('Jane Mine');
  });

  it('preserves characters typed while a remote version response is in flight', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Typing CV', makeCv({ fullName: 'Jane', summary: 'Old' }));
    await openCv(cv.id);

    // Intercept the next conditional GET and hold it until the user finishes typing.
    let releaseGet: () => void = () => undefined;
    let pollStarted = false;
    const gate = new Promise<void>((resolve) => {
      releaseGet = resolve;
    });
    api.changeElsewhere(cv.id, makeCv({ fullName: 'Jane', summary: 'From MCP' }));
    server.use(
      http.get('*/api/v1/cvs/:id', async ({ request }) => {
        if (request.headers.has('If-None-Match') && !pollStarted) {
          pollStarted = true;
          await gate;
        }
        return undefined;
      }),
    );

    await waitFor(() => {
      expect(pollStarted).toBe(true);
    });

    // User types while the GET is still in flight.
    await user.type(screen.getByLabelText('Full name'), ' Typing');
    releaseGet();

    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue('From MCP');
    });
    expect(screen.getByLabelText('Full name')).toHaveValue('Jane Typing');
  });

  it('does not poll while the page is hidden and checks again when visible', async () => {
    const cv = api.seed('Hidden CV', makeCv({ fullName: 'Jane' }));
    await openCv(cv.id);

    act(() => {
      setVisibility('hidden');
    });
    const countWhenHidden = api.requests.filter((r) => r.method === 'GET').length;

    await act(() => new Promise((resolve) => setTimeout(resolve, 140)));
    expect(api.requests.filter((r) => r.method === 'GET').length).toBe(countWhenHidden);

    api.changeElsewhere(cv.id, makeCv({ fullName: 'Jane Visible' }));
    act(() => {
      setVisibility('visible');
    });

    await waitFor(() => {
      expect(screen.getByLabelText('Full name')).toHaveValue('Jane Visible');
    });
  });

  it('backs off when the server stops answering and recovers when it comes back', async () => {
    const cv = api.seed('Offline CV', makeCv({ fullName: 'Jane' }));
    await openCv(cv.id);

    let failServer = true;
    let failedPolls = 0;
    server.use(
      http.get('*/api/v1/cvs/:id', ({ request }) => {
        if (failServer && request.headers.has('If-None-Match')) {
          failedPolls++;
          return HttpResponse.error();
        }
        return undefined;
      }),
    );

    // Wait for first failed poll, then confirm backoff prevents rapid retries (backoffMs[0] = 250ms).
    await waitFor(() => {
      expect(failedPolls).toBeGreaterThanOrEqual(1);
    });
    const afterFirstFail = failedPolls;
    await act(() => new Promise((resolve) => setTimeout(resolve, 120)));
    expect(failedPolls).toBe(afterFirstFail);

    // Server comes back with a newer version.
    failServer = false;
    api.changeElsewhere(cv.id, makeCv({ fullName: 'Jane Back Online' }));
    act(() => {
      fireEvent(window, new Event('online'));
    });

    await waitFor(() => {
      expect(screen.getByLabelText('Full name')).toHaveValue('Jane Back Online');
    });
  });
});
