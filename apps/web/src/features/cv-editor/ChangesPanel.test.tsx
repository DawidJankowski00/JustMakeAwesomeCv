import { emptyState, type CvState } from '@jmac/cv-engine';
import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear } from 'idb-keyval';
import { http, HttpResponse } from 'msw';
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
  accent?: string;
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
  if (patch.accent !== undefined) {
    cv.settings.accent = patch.accent;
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

async function openChangesPanel(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: /Changes/ }));
  return screen.findByRole('complementary', { name: 'Changes' });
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
    // Starts closed for a first-time user.
    expect(screen.queryByRole('complementary', { name: 'Changes' })).not.toBeInTheDocument();
    const panel = await openChangesPanel(user);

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
    expect(g2.querySelector('del.diff-del')?.textContent).toContain('Old');
    expect(g2.querySelector('ins.diff-ins')?.textContent).toContain('Senior');

    // Clicking the Summary change jumps focus to the Summary textarea.
    const summaryChange = within(g2).getByRole('button', { name: /Summary/i });
    await user.click(summaryChange);
    expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Profile summary' }));
  });

  it('jumps to the current position of a shifted entry, keeps emptied fields clickable, and renders settings as plain text', async () => {
    const user = userEvent.setup();
    const v1 = makeCv({
      summary: 'Will be cleared',
      accent: '#2563eb',
      experience: [{ company: 'Acme', role: 'Dev', description: 'Old desc' }],
    });
    const v2 = makeCv({
      summary: '',
      accent: '#dc2626',
      experience: [{ company: 'Acme', role: 'Dev', description: 'Updated Acme desc' }],
    });
    // Version 3 inserts NewCo above Acme, shifting Acme from index 0 to index 1.
    const v3 = makeCv({
      summary: '',
      accent: '#dc2626',
      experience: [
        { company: 'NewCo', role: 'Lead', description: 'NewCo desc' },
        { company: 'Acme', role: 'Dev', description: 'Updated Acme desc' },
      ],
    });

    const cv = api.seed('Shifted CV', v1, v2, v3);
    await openCv(cv.id);
    const panel = await openChangesPanel(user);

    const g2 = await within(panel).findByRole('region', { name: 'Version 2' });
    // Settings change (accent) is shown as static text, not a dead button.
    await waitFor(() => {
      expect(within(g2).getByText(/Accent colour/)).toBeInTheDocument();
    });
    expect(within(g2).queryByRole('button', { name: /Accent colour/ })).not.toBeInTheDocument();

    // Emptied Summary field is still clickable and focuses the Summary textarea.
    await user.click(within(g2).getByRole('button', { name: /Summary/i }));
    expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Profile summary' }));

    // Clicking v2's Acme description focuses Acme at its CURRENT index 1, not NewCo at index 0.
    await user.click(within(g2).getByRole('button', { name: /Acme.*Description/i }));
    const acmeDesc = document.querySelector<HTMLTextAreaElement>(
      '[data-cv-field="experience.1.description"]',
    );
    expect(acmeDesc).not.toBeNull();
    expect(document.activeElement).toBe(acmeDesc);
    expect(acmeDesc).toHaveValue('Updated Acme desc');
  });

  it('does not lead from a removed job to another one at the same company', async () => {
    const dev = { company: 'Acme', role: 'Dev', start: '2016', description: 'Old' };
    const lead = { company: 'Acme', role: 'Lead', start: '2020', description: 'Led' };
    const devAgain = { company: 'Beta', role: 'QA', start: '2012', description: 'Old' };
    const qa = { company: 'Beta', role: 'QA', start: '2014', description: 'Tests' };
    const intern = { company: 'Gamma', role: 'Intern', start: '2010', description: 'Old' };
    const cv = api.seed(
      'Two jobs CV',
      makeCv({ experience: [dev, lead, devAgain, qa, intern] }),
      makeCv({
        experience: [
          { ...dev, description: 'New' },
          lead,
          { ...devAgain, description: 'New' },
          qa,
          { ...intern, description: 'New' },
        ],
      }),
      // Dev at Acme and the first QA at Beta are removed; Intern is only called something else.
      makeCv({ experience: [lead, qa, { ...intern, role: 'Trainee', description: 'New' }] }),
    );
    await openCv(cv.id);
    const user = userEvent.setup();
    const panel = await openChangesPanel(user);
    const g2 = await within(panel).findByRole('region', { name: 'Version 2' });

    expect(await within(g2).findByText(/Dev — Acme, /)).toBeInTheDocument();
    expect(within(g2).getByText(/QA — Beta, /)).toBeInTheDocument();
    expect(within(g2).queryByRole('button', { name: /Acme/ })).not.toBeInTheDocument();
    expect(within(g2).queryByRole('button', { name: /Beta/ })).not.toBeInTheDocument();

    await user.click(within(g2).getByRole('button', { name: /Gamma/ }));
    expect(document.activeElement).toBe(
      document.querySelector('[data-cv-field="experience.2.description"]'),
    );
  });

  it('does not lead from a removed job to one added later at the same company', async () => {
    const cv = api.seed(
      'Replaced job CV',
      makeCv({ experience: [{ company: 'Acme', role: 'Dev', start: '2016', description: 'Old' }] }),
      makeCv({ experience: [{ company: 'Acme', role: 'Dev', start: '2016', description: 'New' }] }),
      makeCv({ experience: [{ company: 'Acme', role: 'Lead', start: '2020' }] }),
    );
    await openCv(cv.id);
    const panel = await openChangesPanel(userEvent.setup());
    const g2 = await within(panel).findByRole('region', { name: 'Version 2' });

    expect(await within(g2).findByText(/Dev — Acme, /)).toBeInTheDocument();
    expect(within(g2).queryByRole('button', { name: /Acme/ })).not.toBeInTheDocument();
  });

  it('leaves Tab to the form beside the drawer at 1100 px', async () => {
    window.innerWidth = 1100;
    const user = userEvent.setup();
    const cv = api.seed('Drawer CV', makeCv({ fullName: 'Jane' }));
    await openCv(cv.id);
    const panel = await openChangesPanel(user);
    expect(within(panel).getByRole('button', { name: 'Close' })).toHaveFocus();

    await user.click(screen.getByRole('textbox', { name: 'Full name' }));
    await user.tab();
    expect(screen.getAllByRole('textbox', { name: 'Job title' })[0]).toHaveFocus();
    await user.tab({ shift: true });
    expect(screen.getByRole('textbox', { name: 'Full name' })).toHaveFocus();
    expect(panel).toBeInTheDocument();
  });

  it('keeps Tab in the sheet at 375 px, and in the question about a conflict above it', async () => {
    window.innerWidth = 375;
    const user = userEvent.setup();
    const cv = api.seed('Sheet CV', makeCv({ summary: 'One' }));
    await openCv(cv.id);
    const summary = screen.getByRole('textbox', { name: 'Profile summary' });
    const panel = await openChangesPanel(user);
    await within(panel).findByRole('region', { name: 'Version 1' });

    act(() => {
      summary.focus();
    });
    await user.tab();
    expect(within(panel).getByRole('button', { name: 'Close' })).toHaveFocus();
    await user.tab({ shift: true });
    expect(panel).toContainElement(document.activeElement as HTMLElement);

    // The same field changed here and elsewhere: the question opens above the sheet.
    await user.type(summary, ' mine');
    api.changeElsewhere(cv.id, makeCv({ summary: 'Theirs' }));
    const question = await screen.findByRole('alertdialog');
    const seen = new Set<HTMLElement>();
    const reach = async (options?: { shift: boolean }) => {
      seen.clear();
      for (let i = 0; i < 20; i++) {
        await user.tab(options);
        const active = document.activeElement as HTMLElement;
        expect(panel.contains(active) || question.contains(active)).toBe(true);
        seen.add(active);
      }

      for (const button of within(question).getAllByRole('button')) {
        expect(seen).toContain(button);
      }
      expect(seen).toContain(within(panel).getByRole('button', { name: 'Close' }));
    };
    await reach();
    await reach({ shift: true });
  });

  it('shows unsaved edits as a group at the top and restores an older version', async () => {
    const user = userEvent.setup();
    const cv = api.seed(
      'History CV',
      makeCv({ fullName: 'Jane', summary: 'First summary' }),
      makeCv({ fullName: 'Jane', summary: 'Second summary' }),
    );
    await openCv(cv.id);
    const panel = await openChangesPanel(user);

    const summary = screen.getByRole('textbox', { name: 'Profile summary' });
    await user.clear(summary);
    await user.type(summary, 'Draft summary');

    const unsaved = await within(panel).findByRole('region', { name: 'Unsaved changes' });
    expect(within(unsaved).getByText('Summary')).toBeInTheDocument();
    expect(unsaved.querySelector('ins.diff-ins')?.textContent).toContain('Draft');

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

  it('keeps text typed while Go back to this version is still running', async () => {
    const user = userEvent.setup();
    const cv = api.seed(
      'Slow Restore CV',
      makeCv({ fullName: 'Jane', summary: 'First summary' }),
      makeCv({ fullName: 'Jane', summary: 'Second summary' }),
    );
    await openCv(cv.id);
    const panel = await openChangesPanel(user);

    let releaseRestore: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      releaseRestore = resolve;
    });
    server.use(
      http.post('*/api/v1/cvs/:id/versions/:no/restore', async () => {
        await gate;
        return undefined;
      }),
    );

    const g1 = await within(panel).findByRole('region', { name: 'Version 1' });
    await user.click(within(g1).getByRole('button', { name: 'Go back to this version' }));

    // Type into Summary while restore is in flight.
    await user.type(screen.getByRole('textbox', { name: 'Profile summary' }), ' TYPED');
    releaseRestore();

    expect(await screen.findByText('Version 1 restored as version 3.')).toBeInTheDocument();
    // Typed text survived as unsaved edits instead of being wiped by the restore response.
    expect(screen.getByRole('textbox', { name: 'Profile summary' })).toHaveValue(
      'Second summary TYPED',
    );
    expect(
      await within(panel).findByRole('region', { name: 'Unsaved changes' }),
    ).toBeInTheDocument();
  });

  it('flashes a field changed externally and does not flash the neighbour of a removed entry', async () => {
    const cv = api.seed(
      'Highlight CV',
      makeCv({
        summary: 'Old',
        experience: [
          { company: 'Acme', role: 'Dev', description: 'A' },
          { company: 'Beta', role: 'QA', description: 'B' },
          { company: 'Gamma', role: 'Ops', description: 'C' },
        ],
      }),
    );
    await openCv(cv.id);

    // Remote update changes Summary and removes Acme (shifting Beta to index 0).
    api.changeElsewhere(
      cv.id,
      makeCv({
        summary: 'New externally',
        experience: [
          { company: 'Beta', role: 'QA', description: 'B' },
          { company: 'Gamma', role: 'Ops', description: 'C' },
        ],
      }),
    );

    const summaryEl = screen.getByRole('textbox', { name: 'Profile summary' });
    await waitFor(() => {
      expect(summaryEl).toHaveValue('New externally');
      expect(summaryEl).toHaveClass('cv-field-flash');
    });
    // Beta (now at experience.0) did not change and must not flash.
    const betaEntry = document.querySelector<HTMLElement>('[data-cv-field="experience.0"]');
    expect(betaEntry).not.toBeNull();
    expect(betaEntry).not.toHaveClass('cv-field-flash');
  });

  it('shows errors with Try again when the version list or a single version fails to load', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Error CV', makeCv({ summary: 'V1' }), makeCv({ summary: 'V2' }));
    await openCv(cv.id);

    // 1) List fails with 500 -> shows alert + Try again, never "No saved versions yet."
    let failList = true;
    server.use(
      http.get('*/api/v1/cvs/:id/versions', () => {
        if (failList) {
          return new HttpResponse(null, { status: 500 });
        }
        return undefined;
      }),
    );

    const panel = await openChangesPanel(user);
    expect(
      await within(panel).findByText('Could not load the change history.'),
    ).toBeInTheDocument();
    expect(within(panel).queryByText('No saved versions yet.')).not.toBeInTheDocument();

    // 2) Retry list succeeds, but version 2 content fails with 500 -> shows version error + Try again.
    failList = false;
    let failVersion2 = true;
    server.use(
      http.get('*/api/v1/cvs/:id/versions/:no', ({ params }) => {
        if (failVersion2 && Number(params.no) === 2) {
          return new HttpResponse(null, { status: 500 });
        }
        return undefined;
      }),
    );

    await user.click(within(panel).getByRole('button', { name: 'Try again' }));
    const g2 = await within(panel).findByRole('region', { name: 'Version 2' });
    expect(
      await within(g2).findByText('Could not load the changes of this version.'),
    ).toBeInTheDocument();

    // 3) Retry version 2 succeeds and shows the diff.
    failVersion2 = false;
    await user.click(within(g2).getByRole('button', { name: 'Try again' }));
    await waitFor(() => {
      expect(within(g2).getByText('Summary')).toBeInTheDocument();
    });
  });

  it('loads the latest 20 versions first and fetches older ones only on demand', async () => {
    const user = userEvent.setup();
    const versions = Array.from({ length: 23 }, (_, i) =>
      makeCv({ fullName: 'Jane', summary: `Version ${String(i + 1)}` }),
    );
    const cv = api.seed('Long History', ...versions);
    await openCv(cv.id);

    const panel = await openChangesPanel(user);
    await within(panel).findByRole('region', { name: 'Version 23' });
    await within(panel).findByRole('region', { name: 'Version 4' });
    expect(within(panel).queryByRole('region', { name: 'Version 3' })).not.toBeInTheDocument();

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

  it('counts changed places on the badge while closed and remembers open state', async () => {
    const user = userEvent.setup();
    const cv = api.seed('Badge CV', makeCv({ fullName: 'Jane', summary: 'V1', skills: 'JS' }));
    await openCv(cv.id);

    const changesBtn = screen.getByRole('button', { name: /Changes/ });
    expect(changesBtn).toHaveAttribute('aria-expanded', 'false');

    // One external version changing two places (summary + skills) -> badge shows 2.
    api.changeElsewhere(
      cv.id,
      makeCv({ fullName: 'Jane', summary: 'V2 from assistant', skills: 'JS, Rust' }),
      undefined,
      'Ai',
    );
    await waitFor(() => {
      expect(changesBtn.querySelector('.badge')?.textContent).toBe('2');
    });

    // Opening clears the badge, remembers '1', and shows the new version at the top.
    await user.click(changesBtn);
    expect(changesBtn.querySelector('.badge')).toBeNull();
    expect(localStorage.getItem('jmac:editor:changesOpen')).toBe('1');
    const panel = await screen.findByRole('complementary', { name: 'Changes' });
    await within(panel).findByRole('region', { name: 'Version 2' });
  });
});
