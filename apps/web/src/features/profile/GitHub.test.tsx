import type { Schemas } from '@jmac/api-client';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeProfileApi } from '../../test/fakeProfileApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import type { Project } from './api';
import {
  accountOf,
  isAccount,
  mergeTech,
  toProjectDraft,
  type GitHubRepository,
  type ProjectProposal,
} from './github';

const repository = (name: string, fields: Partial<GitHubRepository> = {}): GitHubRepository => ({
  account: 'ada',
  name,
  url: `https://github.com/ada/${name}`,
  description: null,
  language: 'C#',
  topics: [],
  stars: 0,
  isFork: false,
  isArchived: false,
  createdAt: null,
  pushedAt: null,
  projectId: null,
  ...fields,
});

const tech = (name: string): Schemas['RepositoryTechnology'] => ({
  skillId: name,
  name,
  source: 'Languages',
});

const proposal = (fields: Partial<ProjectProposal> = {}): ProjectProposal => ({
  repository: repository('budget'),
  descriptionPl: 'Dzieli rachunki.',
  descriptionEn: 'Splits bills.',
  elements: [
    {
      textPl: 'Testy',
      textEn: 'Integration tests',
      kind: 'Quality',
      source: 'Readme',
      evidence: 'Every endpoint has integration tests',
    },
  ],
  technologies: [tech('C#'), tech('Docker')],
  warnings: [],
  readmeTruncated: false,
  source: { provider: 'Gemini', model: 'm', promptVersion: 'v', cached: false },
  ...fields,
});

const project = (fields: Partial<Project> = {}): Project => ({
  id: 'p1',
  name: 'My budget',
  link: 'https://github.com/ada/budget',
  descriptionPl: null,
  descriptionEn: null,
  tech: 'React, c#',
  isPublic: false,
  sortOrder: 3,
  elements: [],
  ...fields,
});

describe('the rules of a project from GitHub', () => {
  it('reads the account from a name, an @name or a link, and knows what is one', () => {
    expect(
      [' ada ', '@ada', 'https://github.com/ada/tool', 'github.com/ada'].map(accountOf),
    ).toEqual(['ada', 'ada', 'ada', 'ada']);
    expect(['ada', 'a-b', 'A1'].every(isAccount)).toBe(true);
    expect(
      ['', '-a', 'a-', 'a--b', 'a b', 'a/b', 'ą', 'a'.repeat(40)].some((name) => isAccount(name)),
    ).toBe(false);
  });

  it('keeps the technologies written before and adds only new ones', () => {
    expect(mergeTech('React, c#', [tech('C#'), tech('Docker')])).toBe('React, c#, Docker');
    expect(mergeTech('', [tech('C#')])).toBe('C#');
  });

  it('fills in a new public project from the proposal', () => {
    const { values, otherDescription } = toProjectDraft(
      repository('budget'),
      [tech('C#')],
      proposal(),
      undefined,
      40,
    );

    expect(values.fields).toMatchObject({
      name: 'budget',
      link: 'https://github.com/ada/budget',
      tech: 'C#',
      descriptionPl: 'Dzieli rachunki.',
      descriptionEn: 'Splits bills.',
    });
    expect(values.flags.isPublic).toBe(true);
    expect(values.items).toMatchObject([
      { id: null, textEn: 'Integration tests', kind: 'Quality' },
    ]);
    expect(otherDescription).toBeNull();
  });

  it('never replaces what the user wrote in a project it updates', () => {
    const existing = project({
      descriptionEn: 'My own words.',
      elements: [
        { id: 'e1', textPl: null, textEn: 'integration tests ', kind: 'Feature', sortOrder: 0 },
        { id: 'e2', textPl: 'Moje', textEn: null, kind: 'Result', sortOrder: 1 },
      ],
    });
    const added = {
      textPl: null,
      textEn: 'Runs in Docker',
      kind: 'Deployment' as const,
      source: 'Readme' as const,
      evidence: 'x',
    };

    const { values, otherDescription } = toProjectDraft(
      repository('budget'),
      [tech('C#'), tech('Docker')],
      proposal({ elements: [...proposal().elements, added] }),
      existing,
      40,
    );

    expect(values.fields).toMatchObject({
      name: 'My budget',
      tech: 'React, c#, Docker',
      descriptionPl: 'Dzieli rachunki.',
      descriptionEn: 'My own words.',
    });
    expect(values.flags.isPublic).toBe(false);
    expect(values.items.map((item) => [item.id, item.textEn])).toEqual([
      ['e1', 'integration tests '],
      ['e2', ''],
      [null, 'Runs in Docker'],
    ]);
    expect(otherDescription).toEqual({ pl: 'Dzieli rachunki.', en: 'Splits bills.' });
  });

  it('never drops elements of a full project', () => {
    const elements = [1, 2].map((n) => ({
      id: `e${String(n)}`,
      textPl: null,
      textEn: `Own ${String(n)}`,
      kind: 'Feature' as const,
      sortOrder: n,
    }));

    const { values } = toProjectDraft(
      repository('budget'),
      [],
      proposal(),
      project({ elements }),
      2,
    );

    expect(values.items.map((item) => item.textEn)).toEqual(['Own 1', 'Own 2']);
  });
});

// Lazy routes load slowly on a cold CI runner.
describe('projects from GitHub', { timeout: 20_000 }, () => {
  let api: FakeProfileApi;
  let requests: string[];
  let repositories: GitHubRepository[];

  const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
    HttpResponse.json(
      { status, title: code, code, ...extra },
      { status, headers: { 'Content-Type': 'application/problem+json' } },
    );

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    api = new FakeProfileApi();
    requests = [];
    repositories = [
      repository('budget', { description: 'Splits <b>bills</b>', topics: ['bills'], stars: 7 }),
      repository('copied', { isFork: true }),
      repository('old', { isArchived: true }),
    ];
    server.use(
      ...api.handlers(),
      http.get('*/api/v1/github/:account/repositories', ({ params }) => {
        requests.push(`list:${String(params.account)}`);
        return HttpResponse.json({ account: params.account, repositories, truncated: false });
      }),
      http.get('*/api/v1/github/:account/repositories/:name', ({ params }) => {
        requests.push(`draft:${String(params.name)}`);
        return HttpResponse.json({
          repository: repositories.find((r) => r.name === params.name),
          technologies: [tech('C#')],
          hasReadme: true,
        });
      }),
      http.post('*/api/v1/ai/github/:account/repositories/:name/describe', ({ params }) => {
        requests.push(`describe:${String(params.name)}`);
        return HttpResponse.json(
          proposal({
            repository: repositories.find((r) => r.name === params.name) ?? repository('x'),
            warnings: [{ code: 'technology_not_in_repository', text: 'Kubernetes' }],
          }),
        );
      }),
    );
    fakeAuth();
  });

  const show = async (account = 'ada') => {
    const user = userEvent.setup();
    await renderApp('/profile?section=projects');
    await user.click(
      await screen.findByRole('button', { name: 'Add from GitHub' }, { timeout: 10_000 }),
    );
    expect(requests).toEqual([]);
    await user.type(screen.getByLabelText('GitHub account'), account);
    await user.click(screen.getByRole('button', { name: 'Show repositories' }));
    return user;
  };
  const projectRequests = (method: string) =>
    api.requests.filter(
      (r) => r.method === method && r.url.pathname.startsWith('/api/v1/profile/projects'),
    );

  it('lists the repositories once asked, forks and archived ones on request', async () => {
    const user = await show('https://github.com/ada');

    const list = within(await screen.findByRole('list', { name: 'Repositories' }));
    expect(requests).toEqual(['list:ada']);
    expect(list.getAllByRole('listitem')).toHaveLength(1);
    const link = list.getByRole('link', { name: 'budget' });
    expect(link).toHaveAttribute('href', 'https://github.com/ada/budget');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    // Text of others is never markup.
    expect(list.getByText('Splits <b>bills</b>')).toBeVisible();
    expect(list.getByText('C# · bills · stars: 7')).toBeVisible();

    await user.click(screen.getByLabelText('Show forks and archived repositories too'));
    expect(list.getAllByRole('listitem')).toHaveLength(3);
    expect(list.getByText('fork')).toBeVisible();
    expect(list.getByText('archived')).toBeVisible();
  });

  it('sends nothing for a name that is not an account', async () => {
    await show('two--dashes');

    expect(await screen.findByText('This is not a GitHub account name.')).toBeVisible();
    expect(requests).toEqual([]);
  });

  it('shows the proposal with its sources, and saves only what the user approves', async () => {
    const user = await show();
    await user.click(await screen.findByRole('button', { name: 'Describe with AI: budget' }));

    const heading = await screen.findByRole('heading', { name: 'New project: budget' });
    expect(heading).toHaveFocus();
    expect(screen.getByText('README: “Every endpoint has integration tests”')).toBeVisible();
    expect(screen.getByText('Technologies: C# (languages), Docker (languages).')).toBeVisible();
    expect(screen.getByText('the repository does not name this technology')).toBeVisible();
    expect(projectRequests('POST')).toHaveLength(0);

    const form = within(screen.getByRole('form', { name: 'Project from budget' }));
    expect(form.getByLabelText('Description (English)')).toHaveValue('Splits bills.');
    await user.clear(form.getByLabelText('Description (English)'));
    await user.type(form.getByLabelText('Description (English)'), 'Splits household bills.');
    await user.click(form.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"budget" saved.')).toBeVisible();
    expect(projectRequests('POST')[0]?.body).toEqual({
      name: 'budget',
      link: 'https://github.com/ada/budget',
      descriptionPl: 'Dzieli rachunki.',
      descriptionEn: 'Splits household bills.',
      tech: 'C#, Docker',
      isPublic: true,
      sortOrder: 0,
      elements: [{ id: null, textPl: 'Testy', textEn: 'Integration tests', kind: 'Quality' }],
    });
    expect(screen.queryByRole('form', { name: 'Project from budget' })).toBeNull();
    // The list is read again: it now names the project.
    await waitFor(() => {
      expect(requests.filter((r) => r === 'list:ada')).toHaveLength(2);
    });
  });

  it('updates the project made from the repository instead of adding a second one', async () => {
    api.profile.projects.push(project({ descriptionEn: 'My own words.' }));
    repositories[0] = repository('budget', { projectId: 'p1' });
    const user = await show();
    expect(await screen.findByText('in My skills')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Describe with AI: budget' }));

    expect(
      await screen.findByRole('heading', { name: 'Update of a project you already have: budget' }),
    ).toBeVisible();
    expect(screen.getByText('Proposed description (yours stays in the form)')).toBeVisible();
    const form = within(screen.getByRole('form', { name: 'Project from budget' }));
    expect(form.getByLabelText('Description (English)')).toHaveValue('My own words.');
    await user.click(form.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"My budget" saved.')).toBeVisible();
    expect(projectRequests('POST')).toHaveLength(0);
    expect(projectRequests('PUT')[0]?.url.pathname).toBe('/api/v1/profile/projects/p1');
    expect(projectRequests('PUT')[0]?.body).toMatchObject({
      sortOrder: 3,
      descriptionEn: 'My own words.',
    });
  });

  it('updates a project added elsewhere since the page opened', async () => {
    repositories[0] = repository('budget', { projectId: 'p1' });
    const user = await show();
    await screen.findByText('in My skills');
    api.profile.projects.push(project({ descriptionEn: 'Added in the desktop app.' }));
    await user.click(screen.getByRole('button', { name: 'Fill in without AI: budget' }));

    const form = within(await screen.findByRole('form', { name: 'Project from budget' }));
    expect(form.getByLabelText('Description (English)')).toHaveValue('Added in the desktop app.');
    await user.click(form.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('"My budget" saved.')).toBeVisible();
    expect(projectRequests('POST')).toHaveLength(0);
  });

  it('works without AI', async () => {
    const user = await show();
    await user.click(await screen.findByRole('button', { name: 'Fill in without AI: budget' }));

    const form = within(await screen.findByRole('form', { name: 'Project from budget' }));
    expect(form.getByLabelText(/Project name/)).toHaveValue('budget');
    expect(form.getByLabelText('Technologies')).toHaveValue('C#');
    expect(form.getByLabelText('Description (English)')).toHaveValue('');
    expect(screen.getByText(/Write the description yourself/)).toBeVisible();
    expect(requests).toEqual(['list:ada', 'draft:budget']);
  });

  it('offers to go on without AI when the model fails', async () => {
    server.use(
      http.post('*/api/v1/ai/github/:account/repositories/:name/describe', () =>
        problem(503, 'ai_not_configured'),
      ),
    );
    const user = await show();
    await user.click(await screen.findByRole('button', { name: 'Describe with AI: budget' }));

    expect(
      await screen.findByText(
        'AI is not set up on this server. You can fill in the project without AI.',
      ),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Fill in without AI: budget' })).toBeEnabled();
  });

  it("says when GitHub's limit resets, and asks again only on the next click", async () => {
    let answers = 0;
    server.use(
      http.get('*/api/v1/github/:account/repositories', () => {
        answers++;
        return problem(429, 'github_rate_limited', { availableAt: '2026-11-25T13:30:00Z' });
      }),
    );
    const user = await show();

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /GitHub's hourly limit is used up\. Try again on .*2026/,
    );
    expect(answers).toBe(1);
    await user.click(screen.getByRole('button', { name: 'Show repositories' }));
    await waitFor(() => {
      expect(answers).toBe(2);
    });
  });

  it('keeps the form when saving fails, and drops it on cancel', async () => {
    api.profile.projects.push(project());
    repositories[0] = repository('budget', { projectId: 'p1' });
    api.failUpdates = 500;
    const user = await show();
    await user.click(await screen.findByRole('button', { name: 'Fill in without AI: budget' }));
    const form = within(await screen.findByRole('form', { name: 'Project from budget' }));
    await user.click(form.getByRole('button', { name: 'Save' }));
    expect(await form.findByRole('alert')).toBeVisible();

    await user.click(form.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('form', { name: 'Project from budget' })).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Close' }));
    expect(screen.getByRole('button', { name: 'Add from GitHub' })).toBeVisible();
  });
});
