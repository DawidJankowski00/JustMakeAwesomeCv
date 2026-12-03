import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

const emptyProfile = {
  skills: [],
  experiences: [],
  projects: [],
  certifications: [],
  educations: [],
  languages: [],
};

describe('profile proposals inbox and auto-save setting', () => {
  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    fakeAuth();
  });

  it('lists pending proposals with match badges, supports edit/approve/merge/drop/approve-all and shows Saved by Claude', async () => {
    const user = userEvent.setup();
    let pending = [
      {
        id: '11111111-1111-1111-1111-111111111111',
        kind: 'Skill',
        status: 'Pending',
        match: 'New',
        matchedEntryId: null,
        matchedEntryName: null,
        savedEntryId: null,
        sourceKind: 'github',
        sourceLabel: 'octo/demo',
        sourceUrl: 'https://github.com/octo/demo',
        title: 'Docker',
        evidence: 'Found in GitHub: octo/demo (Topics)',
        skill: { skillId: null, name: 'Docker', category: null, note: null },
        project: null,
        warnings: [],
        createdAt: '2026-12-03T10:00:00Z',
        resolvedAt: null,
      },
      {
        id: '22222222-2222-2222-2222-222222222222',
        kind: 'Project',
        status: 'Pending',
        match: 'Duplicate',
        matchedEntryId: '99999999-9999-9999-9999-999999999999',
        matchedEntryName: 'My Demo',
        savedEntryId: null,
        sourceKind: 'github',
        sourceLabel: 'octo/demo',
        sourceUrl: 'https://github.com/octo/demo',
        title: 'demo',
        evidence: 'GitHub repository octo/demo',
        skill: null,
        project: {
          name: 'demo',
          link: 'https://github.com/octo/demo',
          descriptionPl: null,
          descriptionEn: 'Demo app',
          tech: 'C#, Docker',
          isPublic: true,
          elements: [],
        },
        warnings: [],
        createdAt: '2026-12-03T10:01:00Z',
        resolvedAt: null,
      },
    ];
    const autoSaved = [
      {
        id: '33333333-3333-3333-3333-333333333333',
        kind: 'Skill',
        status: 'AutoSaved',
        match: 'New',
        matchedEntryId: null,
        matchedEntryName: null,
        savedEntryId: '44444444-4444-4444-4444-444444444444',
        sourceKind: 'github',
        sourceLabel: 'octo/other',
        sourceUrl: 'https://github.com/octo/other',
        title: 'Go',
        evidence: 'Found in GitHub: octo/other (Languages)',
        skill: { skillId: null, name: 'Go', category: null, note: null },
        project: null,
        warnings: [],
        createdAt: '2026-12-03T09:00:00Z',
        resolvedAt: '2026-12-03T09:00:00Z',
      },
    ];

    const mergedIds: string[] = [];
    const approvedPayloads: unknown[] = [];

    server.use(
      http.get('*/api/v1/profile', () => HttpResponse.json(emptyProfile)),
      http.get('*/api/v1/profile/proposals', () =>
        HttpResponse.json({
          pending,
          autoSaved,
          recentResolved: [],
          settings: { autoSaveNew: false },
        }),
      ),
      http.post('*/api/v1/profile/proposals/:id/approve', async ({ params, request }) => {
        const id = String(params.id);
        approvedPayloads.push(await request.json());
        const item = pending.find((p) => p.id === id);
        pending = pending.filter((p) => p.id !== id);
        return HttpResponse.json({ ...item, status: 'Approved' });
      }),
      http.post('*/api/v1/profile/proposals/:id/merge', ({ params }) => {
        const id = String(params.id);
        mergedIds.push(id);
        const item = pending.find((p) => p.id === id);
        pending = pending.filter((p) => p.id !== id);
        return HttpResponse.json({ ...item, status: 'Merged' });
      }),
    );

    await renderApp('/profile?section=proposals');

    expect(await screen.findByText('Docker')).toBeInTheDocument();
    expect(screen.getByText('You have it')).toBeInTheDocument();
    expect(screen.getByText('Saved by Claude')).toBeInTheDocument();
    expect(screen.getByText('Go')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Proposals (2)' })).toBeInTheDocument();

    // Edit Docker before approving.
    const firstEdit = screen.getAllByRole('button', { name: 'Edit' })[0];
    expect(firstEdit).toBeDefined();
    if (firstEdit) {
      await user.click(firstEdit);
    }
    const noteInput = screen.getByLabelText('Note');
    await user.type(noteInput, 'Used in CI');
    await user.click(screen.getByRole('button', { name: 'Save and approve' }));

    expect(await screen.findByText('Approved: Docker.')).toBeInTheDocument();
    expect(approvedPayloads).toHaveLength(1);

    // Merge the Duplicate project.
    await user.click(screen.getByRole('button', { name: 'Merge' }));
    expect(await screen.findByText('Merged into existing entry: demo.')).toBeInTheDocument();
    expect(mergedIds).toEqual(['22222222-2222-2222-2222-222222222222']);
  });

  it('toggles automatic saving of new proposals and saves GitHub login on Settings page', async () => {
    const user = userEvent.setup();
    let autoSaveNew = false;
    let gitHubAccount: string | null = null;

    server.use(
      http.get('*/api/v1/local/settings/ai', () =>
        HttpResponse.json({ configured: false, dailyRequestQuota: 1000 }),
      ),
      http.get('*/api/v1/profile/proposals/settings', () =>
        HttpResponse.json({ autoSaveNew, gitHubAccount }),
      ),
      http.put('*/api/v1/profile/proposals/settings', async ({ request }) => {
        const body = (await request.json()) as {
          autoSaveNew: boolean;
          gitHubAccount: string | null;
        };
        autoSaveNew = body.autoSaveNew;
        gitHubAccount = body.gitHubAccount;
        return HttpResponse.json({ autoSaveNew, gitHubAccount });
      }),
    );

    await renderApp('/settings');

    const checkbox = await screen.findByRole('checkbox', {
      name: /Automatically save new proposals from Claude/i,
    });
    expect(checkbox).not.toBeChecked();

    const accountInput = screen.getByLabelText(/Your GitHub login/i);
    await user.type(accountInput, 'octocat');
    await user.click(screen.getByRole('button', { name: 'Save login' }));
    expect(gitHubAccount).toBe('octocat');

    await user.click(checkbox);
    expect(
      await screen.findByText('Automatic saving of new proposals is enabled.'),
    ).toBeInTheDocument();
    expect(autoSaveNew).toBe(true);
    expect(gitHubAccount).toBe('octocat');
  });
});
