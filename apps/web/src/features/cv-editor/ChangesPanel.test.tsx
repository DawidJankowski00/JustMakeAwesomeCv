import { emptyState, type CvState } from '@jmac/cv-engine';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear } from 'idb-keyval';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { resetCloudEditor } from './cloudStore';
import { liveSyncTiming, resetLiveSyncTiming } from './liveSync';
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

async function openCv(id: string) {
  const router = await renderApp(`/editor/${id}`);
  await screen.findByRole('textbox', { name: 'CV name' }, { timeout: 10_000 });
  return router;
}

describe('Changes panel in the CV editor', { timeout: 20_000 }, () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    resetEditorStore();
    resetCloudEditor();
    resetLiveSyncTiming();
    liveSyncTiming.pollMs = 40;
    liveSyncTiming.backoffMs = [2_000, 4_000, 8_000];
    Object.defineProperty(window, 'innerWidth', {
      configurable: true,
      writable: true,
      value: 1440,
    });
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    api = new FakeCvApi();
    server.use(...api.handlers(), ...new FakeOffersApi().handlers());
    fakeAuth();
  });

  afterEach(() => {
    resetLiveSyncTiming();
  });

  it('shows set, add, remove, move changes with word diffs, warnings, and jumps to the field on click', async () => {
    const user = userEvent.setup();
    const v1 = makeCv({
      fullName: 'Jane',
      summary: 'Old backend developer',
      experience: [
        { company: 'Acme', role: 'Dev', description: 'Built APIs' },
        { company: 'Beta', role: 'QA', description: 'Tested apps' },
      ],
    });
    const v2 = makeCv({
      fullName: 'Jane',
      summary: 'Senior Rust developer',
      experience: [
        { company: 'Beta', role: 'QA', description: 'Tested apps' },
        { company: 'Acme', role: 'Dev', description: 'Built APIs' },
        { company: 'Gamma', role: 'Lead', description: 'Led team' },
      ],
    });
    const v3 = makeCv({
      fullName: 'Jane',
      summary: 'Senior Rust developer',
      experience: [
        { company: 'Beta', role: 'QA', description: 'Tested apps' },
        { company: 'Acme', role: 'Dev', description: 'Built APIs' },
      ],
    });

    const cv = api.seed('Tracked CV', v1);
    api.changeElsewhere(cv.id, v2, undefined, 'Ai', 'Tailored summary and reordered');
    api.setWarnings(cv.id, 2, [{ place: 'summary', technologies: ['Rust'] }]);
    api.changeElsewhere(cv.id, v3, undefined, 'User', 'Removed Gamma');

    await openCv(cv.id);

    const panel = await screen.findByRole('complementary', { name: 'Changes' });
    // Version 3 (remove Gamma)
    const g3 = await within(panel).findByRole('region', { name: 'Version 3' });
    expect(within(g3).getByText(/You/)).toBeInTheDocument();
    expect(within(g3).getByText('Removed Gamma')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(g3).getByText('Removed')).toBeInTheDocument();
    });

    // Version 2 (set summary with del/ins + warning, move Beta/Acme, add Gamma)
    const g2 = await within(panel).findByRole('region', { name: 'Version 2' });
    expect(within(g2).getByText(/Assistant/)).toBeInTheDocument();
    expect(within(g2).getByText('Tailored summary and reordered')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(g2).getByText('Not in My skills: Rust')).toBeInTheDocument();
    });
    expect(within(g2).getByText('Added')).toBeInTheDocument();
    expect(within(g2).getByText('Moved')).toBeInTheDocument();
    // Removed words are inside <del>, added words inside <ins>.
    expect(g2.querySelector('del.diff-del')?.textContent).toContain('Old');
    expect(g2.querySelector('ins.diff-ins')?.textContent).toContain('Senior');

    // Clicking the Summary change jumps focus to the Summary textarea.
    const summaryChange = within(g2).getByRole('button', { name: /Summary/i });
    await user.click(summaryChange);
    expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Profile summary' }));
  });

  it('shows unsaved edits as a group at the top and restores an older version', async () => {
    const user = userEvent.setup();
    const cv = api.seed(
      'History CV',
      makeCv({ fullName: 'Jane', summary: 'First summary' }),
      makeCv({ fullName: 'Jane', summary: 'Second summary' }),
    );
    await openCv(cv.id);

    const panel = await screen.findByRole('complementary', { name: 'Changes' });
    const summary = screen.getByRole('textbox', { name: 'Profile summary' });
    await user.clear(summary);
    await user.type(summary, 'Draft summary');

    // Unsaved changes group appears at the top with the live diff.
    const unsaved = await within(panel).findByRole('region', { name: 'Unsaved changes' });
    expect(within(unsaved).getByText('Summary')).toBeInTheDocument();
    expect(unsaved.querySelector('ins.diff-ins')?.textContent).toContain('Draft');

    // Go back to version 1 (confirming because there are unsaved edits).
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    try {
      const g1 = await within(panel).findByRole('region', { name: 'Version 1' });
      await user.click(within(g1).getByRole('button', { name: 'Go back to this version' }));

      await waitFor(() => {
        expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue(
          'First summary',
        );
      });
      expect(confirm).toHaveBeenCalled();
      expect(await screen.findByText('Version 1 restored as version 3.')).toBeInTheDocument();
      expect(
        within(panel).queryByRole('region', { name: 'Unsaved changes' }),
      ).not.toBeInTheDocument();
    } finally {
      confirm.mockRestore();
    }
  });

  it('loads the latest 20 versions first and fetches older ones only on demand', async () => {
    const user = userEvent.setup();
    const versions = Array.from({ length: 23 }, (_, i) =>
      makeCv({ fullName: 'Jane', summary: `Version ${String(i + 1)}` }),
    );
    const cv = api.seed('Long History', ...versions);
    await openCv(cv.id);

    const panel = await screen.findByRole('complementary', { name: 'Changes' });
    await within(panel).findByRole('region', { name: 'Version 23' });
    await within(panel).findByRole('region', { name: 'Version 4' });
    expect(within(panel).queryByRole('region', { name: 'Version 3' })).not.toBeInTheDocument();

    // Version 2 was not fetched before clicking "Show older versions".
    expect(
      api.requests.some((r) => r.method === 'GET' && r.path === `/api/v1/cvs/${cv.id}/versions/2`),
    ).toBe(false);

    const loadOlder = within(panel).getByRole('button', { name: 'Show older versions (3)' });
    await user.click(loadOlder);

    await within(panel).findByRole('region', { name: 'Version 1' });
    expect(
      api.requests.some((r) => r.method === 'GET' && r.path === `/api/v1/cvs/${cv.id}/versions/2`),
    ).toBe(true);
    expect(
      within(panel).queryByRole('button', { name: /Show older versions/ }),
    ).not.toBeInTheDocument();
  });

  it('remembers closed state and shows a badge count for new external versions until opened', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Badge CV', makeCv({ fullName: 'Jane', summary: 'V1' }));
    await openCv(cv.id);

    // Close the panel; localStorage remembers it.
    const changesBtn = screen.getByRole('button', { name: /Changes/ });
    expect(changesBtn).toHaveAttribute('aria-expanded', 'true');
    await user.click(changesBtn);
    expect(changesBtn).toHaveAttribute('aria-expanded', 'false');
    expect(localStorage.getItem('jmac:editor:changesOpen')).toBe('0');
    expect(screen.queryByRole('complementary', { name: 'Changes' })).not.toBeInTheDocument();

    // External version arrives while closed -> badge appears on Changes button.
    api.changeElsewhere(
      cv.id,
      makeCv({ fullName: 'Jane', summary: 'V2 from assistant' }),
      undefined,
      'Ai',
    );
    await waitFor(() => {
      expect(changesBtn.querySelector('.badge')?.textContent).toBe('1');
    });

    // Opening clears the badge and shows the new version at the top.
    await user.click(changesBtn);
    expect(changesBtn.querySelector('.badge')).toBeNull();
    expect(localStorage.getItem('jmac:editor:changesOpen')).toBe('1');
    const panel = await screen.findByRole('complementary', { name: 'Changes' });
    await within(panel).findByRole('region', { name: 'Version 2' });
  });
});
