import type { MockInstance } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeProfileApi } from '../../test/fakeProfileApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

// Lazy routes load slowly on a cold CI runner.
describe('profile library', { timeout: 20_000 }, () => {
  let api: FakeProfileApi;
  let confirm: MockInstance<typeof window.confirm>;

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    api = new FakeProfileApi();
    server.use(...api.handlers());
    fakeAuth();
    confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
  });

  const sent = (method: string, path: string) =>
    api.requests.filter((r) => r.method === method && r.url.pathname === path);

  const open = async (section: string) => {
    await renderApp(`/profile?section=${section}`);
    return screen.findByRole('heading', { level: 2 }, { timeout: 10_000 });
  };

  it('is reachable from the navigation and marks the current section', async () => {
    const user = userEvent.setup();
    await renderApp('/profile');

    expect(await screen.findByRole('heading', { name: 'Profile library' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'Profile' })).toHaveAttribute('aria-current', 'page');
    const sections = screen.getByRole('navigation', { name: 'Profile sections' });
    expect(within(sections).getByRole('link', { name: 'Skills' })).toHaveAttribute(
      'aria-current',
      'page',
    );

    await user.click(within(sections).getByRole('link', { name: 'Projects' }));
    expect(await screen.findByRole('heading', { name: 'Projects', level: 2 })).toBeVisible();
    expect(screen.getByText('No projects yet.')).toBeVisible();
  });

  it('adds catalogue skills found by alias and new ones, then saves the whole list', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp', { level: 4, yearsOfExperience: 6 });
    await open('skills');

    expect(screen.getByRole('rowheader', { name: /C#/ })).toBeVisible();
    expect(screen.getByRole('button', { name: 'Save skills' })).toBeDisabled();

    await user.type(screen.getByLabelText('Add a skill'), 'k8s');
    await user.click(
      await screen.findByRole('button', { name: 'Add Kubernetes (Cloud & DevOps)' }),
    );
    expect(screen.getByLabelText('Add a skill')).toHaveValue('');

    await user.type(screen.getByLabelText('Add a skill'), 'Bicep');
    await user.selectOptions(await screen.findByLabelText('Category'), 'devops');
    await user.click(screen.getByRole('button', { name: 'Add "Bicep" as a new skill' }));

    await user.type(screen.getByLabelText('Years of Kubernetes'), '99');
    await user.click(screen.getByRole('button', { name: 'Save skills' }));
    expect(screen.getByLabelText('Years of Kubernetes')).toHaveAccessibleDescription(
      'Between 0 and 60.',
    );
    expect(sent('PUT', '/api/v1/profile/skills')).toHaveLength(0);

    await user.clear(screen.getByLabelText('Years of Kubernetes'));
    await user.type(screen.getByLabelText('Years of Kubernetes'), '2,5');
    await user.click(screen.getByLabelText('Highlight Kubernetes'));
    await user.click(screen.getByRole('button', { name: 'Save skills' }));

    expect(await screen.findByText('Skills saved.')).toBeVisible();
    expect(sent('PUT', '/api/v1/profile/skills')[0]?.body).toEqual({
      skills: [
        expect.objectContaining({ skillId: 'skill-csharp', level: 4, yearsOfExperience: 6 }),
        expect.objectContaining({
          skillId: 'skill-kubernetes',
          name: null,
          yearsOfExperience: 2.5,
          isHighlighted: true,
        }),
        expect.objectContaining({ skillId: null, name: 'Bicep', category: 'devops' }),
      ],
    });
    expect(screen.getByRole('rowheader', { name: /Bicep/ })).toHaveTextContent(
      'not in the catalogue yet',
    );
    expect(screen.getByRole('button', { name: 'Save skills' })).toBeDisabled();
  });

  it('discards unsaved skill changes', async () => {
    const user = userEvent.setup();
    api.seedSkill('react');
    await open('skills');

    await user.click(screen.getByRole('button', { name: 'Remove React' }));
    expect(screen.getByText(/No skills yet/)).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Discard changes' }));
    expect(screen.getByRole('rowheader', { name: /React/ })).toBeVisible();
    expect(sent('PUT', '/api/v1/profile/skills')).toHaveLength(0);
  });

  it('edits a position and keeps the IDs of the bullets it keeps', async () => {
    const user = userEvent.setup();
    const job = api.seedExperience({
      role: 'Developer',
      company: 'Acme',
      bullets: [
        { id: null, textPl: 'Migracja do .NET 8', textEn: 'Migrated to .NET 8' },
        { id: null, textPl: 'Stary punkt', textEn: null },
      ],
    });
    const [kept, dropped] = job.bullets;
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Edit Developer — Acme' }));
    const form = screen.getByRole('form', { name: 'Edit: Developer — Acme' });
    await user.click(within(form).getByRole('button', { name: 'Remove Bullet 2' }));
    await user.click(within(form).getByRole('button', { name: 'Add bullet' }));
    await user.type(within(form).getByLabelText('Bullet 2 (English)'), 'Cut build time by half');
    // An empty new row is dropped instead of being refused.
    await user.click(within(form).getByRole('button', { name: 'Add bullet' }));
    await user.clear(within(form).getByLabelText(/Position/));
    await user.type(within(form).getByLabelText(/Position/), 'Senior Developer');
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"Senior Developer — Acme" saved.')).toBeVisible();
    const body = sent('PUT', `/api/v1/profile/experiences/${job.id}`)[0]?.body as {
      bullets: { id: string | null }[];
      sortOrder: number;
    };
    expect(body.bullets).toEqual([
      { id: kept?.id, textPl: 'Migracja do .NET 8', textEn: 'Migrated to .NET 8' },
      { id: null, textPl: null, textEn: 'Cut build time by half' },
    ]);
    expect(body.bullets.map((b) => b.id)).not.toContain(dropped?.id);
    expect(body.sortOrder).toBe(0);
    expect(screen.getByRole('heading', { name: 'Senior Developer — Acme' })).toBeVisible();
    expect(screen.getByText('Bullets: 2')).toBeVisible();
  });

  it('checks required fields before sending and moves to the first invalid one', async () => {
    const user = userEvent.setup();
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Add position' }));
    const form = screen.getByRole('form', { name: 'New position' });
    await user.type(within(form).getByLabelText(/Company/), 'Acme');
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    const role = within(form).getByLabelText(/Position/);
    expect(role).toHaveFocus();
    expect(role).toHaveAccessibleDescription('Required.');
    expect(sent('POST', '/api/v1/profile/experiences')).toHaveLength(0);

    await user.type(role, 'Tester');
    await user.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('heading', { name: 'Tester — Acme' })).toBeVisible();
    expect(screen.queryByRole('form')).toBeNull();
  });

  it('reorders positions at once and saves the new order', async () => {
    const user = userEvent.setup();
    const first = api.seedExperience({ role: 'First', company: 'A' });
    const second = api.seedExperience({ role: 'Second', company: 'B' });
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Move Second — B up' }));

    const headings = () =>
      within(screen.getByRole('list'))
        .getAllByRole('heading', { level: 3 })
        .map((h) => h.textContent);
    expect(headings()).toEqual(['Second — B', 'First — A']);
    await waitFor(() => {
      expect(sent('PUT', `/api/v1/profile/experiences/${second.id}`)[0]?.body).toMatchObject({
        sortOrder: 0,
      });
    });
    expect(sent('PUT', `/api/v1/profile/experiences/${first.id}`)[0]?.body).toMatchObject({
      sortOrder: 1,
    });
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Move Second — B up' })).toBeDisabled();
    });
    expect(headings()).toEqual(['Second — B', 'First — A']);
  });

  it('adds a project with typed elements', async () => {
    const user = userEvent.setup();
    await open('projects');

    await user.click(screen.getByRole('button', { name: 'Add project' }));
    const form = screen.getByRole('form', { name: 'New project' });
    await user.type(within(form).getByLabelText(/Project name/), 'JustMakeAwsomeCv');
    await user.type(within(form).getByLabelText('Technologies'), '.NET, React');
    await user.click(within(form).getByLabelText(/Public project/));
    await user.click(within(form).getByRole('button', { name: 'Add element' }));
    await user.type(within(form).getByLabelText('Element 1 (Polish)'), 'Testy z Testcontainers');
    await user.selectOptions(within(form).getByLabelText('Type of Element 1'), 'Quality');
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('heading', { name: 'JustMakeAwsomeCv' })).toBeVisible();
    expect(sent('POST', '/api/v1/profile/projects')[0]?.body).toEqual({
      name: 'JustMakeAwsomeCv',
      link: null,
      descriptionPl: null,
      descriptionEn: null,
      tech: '.NET, React',
      isPublic: true,
      sortOrder: 0,
      elements: [{ id: null, textPl: 'Testy z Testcontainers', textEn: null, kind: 'Quality' }],
    });
  });

  it('adds and deletes a language with a CVMaker level', async () => {
    const user = userEvent.setup();
    await open('languages');

    await user.click(screen.getByRole('button', { name: 'Add language' }));
    const form = screen.getByRole('form', { name: 'New language' });
    await user.type(within(form).getByLabelText(/Language/), 'English');
    await user.selectOptions(within(form).getByLabelText('Level'), 'Fluent');
    await user.click(within(form).getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('heading', { name: 'English' })).toBeVisible();
    expect(sent('POST', '/api/v1/profile/languages')[0]?.body).toEqual({
      name: 'English',
      level: 'Fluent',
      sortOrder: 0,
    });

    await user.click(screen.getByRole('button', { name: 'Delete English' }));
    expect(await screen.findByText('"English" deleted.')).toBeVisible();
    expect(screen.getByText('No languages yet.')).toBeVisible();
  });

  it('keeps the form open and shows the error when saving fails', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'Developer', company: 'Acme' });
    api.failUpdates = 500;
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Edit Developer — Acme' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Something went wrong');
    expect(screen.getByRole('form', { name: 'Edit: Developer — Acme' })).toBeVisible();
  });

  it('imports a CVMaker file into the library', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'Old', company: 'Gone' });
    await open('import');

    const input = screen.getByLabelText('CVMaker JSON file');
    await user.upload(input, new File(['not json'], 'cv.json', { type: 'application/json' }));
    await user.click(screen.getByRole('button', { name: 'Import' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('This is not a CVMaker JSON file.');
    expect(sent('POST', '/api/v1/profile/import-cvmaker')).toHaveLength(0);

    const cv = { experience: [{ role: 'Imported', company: 'Initech' }] };
    await user.upload(
      input,
      new File([JSON.stringify(cv)], 'cv.json', { type: 'application/json' }),
    );
    await user.click(screen.getByLabelText('Replace the current library'));
    await user.click(screen.getByRole('button', { name: 'Import' }));

    expect(await screen.findByText('Import finished.')).toBeVisible();
    expect(screen.getByText('Positions: 1 (bullets: 0)')).toBeVisible();
    expect(confirm).toHaveBeenCalledOnce();
    const request = sent('POST', '/api/v1/profile/import-cvmaker')[0];
    expect(request?.url.searchParams.get('replace')).toBe('true');
    expect(request?.body).toEqual(cv);

    await user.click(screen.getByRole('link', { name: 'Experience' }));
    expect(await screen.findByRole('heading', { name: 'Imported — Initech' })).toBeVisible();
    expect(screen.queryByRole('heading', { name: 'Old — Gone' })).toBeNull();
  });
});
