import type { MockInstance } from 'vitest';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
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

  /** The rarely used actions of an entry. */
  const more = (user: ReturnType<typeof userEvent.setup>, name: string) =>
    user.click(screen.getByRole('button', { name: `More: ${name}` }));

  it('is reachable from the navigation and marks the current section', async () => {
    const user = userEvent.setup();
    await renderApp('/profile');

    expect(await screen.findByRole('heading', { name: 'My skills' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'My skills' })).toHaveAttribute('aria-current', 'page');
    const sections = screen.getByRole('navigation', { name: 'Sections of My skills' });
    expect(within(sections).getByRole('link', { name: 'Overview' })).toHaveAttribute(
      'aria-current',
      'page',
    );

    await user.click(within(sections).getByRole('link', { name: 'Projects' }));
    expect(await screen.findByRole('heading', { name: 'Projects', level: 2 })).toBeVisible();
    expect(screen.getByText('No projects yet.')).toBeVisible();
  });

  it('adds a skill with Enter, an unknown one with its category, each saved at once', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp', { level: 4, yearsOfExperience: 6 });
    await open('skills');
    const skills = () =>
      sent('PUT', '/api/v1/profile/skills').map((r) => (r.body as { skills: unknown[] }).skills);

    // An alias that finds one skill, without waiting for the suggestions.
    await user.type(screen.getByLabelText('Add a skill'), 'k8s{Enter}');
    expect(await screen.findByText('"Kubernetes" added.')).toBeVisible();
    expect(screen.getByLabelText('Add a skill')).toHaveValue('');
    expect(skills()).toEqual([
      [
        expect.objectContaining({ skillId: 'skill-csharp', level: 4, yearsOfExperience: 6 }),
        expect.objectContaining({ skillId: 'skill-kubernetes', name: null }),
      ],
    ]);

    // Enter never invents a skill the catalogue does not know: its category is chosen first.
    await user.type(screen.getByLabelText('Add a skill'), 'Bicep{Enter}');
    await user.selectOptions(await screen.findByLabelText('Category'), 'devops');
    expect(skills()).toHaveLength(1);
    await user.click(screen.getByRole('button', { name: 'Add "Bicep" as a new skill' }));

    expect(await screen.findByText('"Bicep" added.')).toBeVisible();
    expect(skills()[1]).toContainEqual(
      expect.objectContaining({ skillId: null, name: 'Bicep', category: 'devops' }),
    );
    const devops = within(screen.getByRole('list', { name: 'Cloud & DevOps' }));
    expect(devops.getByText('Bicep').closest('li')).toHaveTextContent('not in the catalogue yet');
  });

  it('shows the skills as text and opens the fields of one at a time', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp', { level: 4, yearsOfExperience: 6, note: 'Since .NET 5' });
    api.seedSkill('react', { level: 3 });
    await open('skills');

    // Only the field that adds a skill.
    expect(screen.getAllByRole('textbox')).toHaveLength(1);
    expect(screen.getByText('C#').closest('li')).toHaveTextContent('4 — advanced · years: 6');
    expect(screen.getByText('Since .NET 5')).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Edit C#' }));
    const form = within(screen.getByRole('form', { name: 'Edit: C#' }));
    expect(screen.getAllByRole('form')).toHaveLength(1);
    expect(screen.getByRole('button', { name: 'Edit React' })).toBeDisabled();
    expect(form.getByLabelText('Last used')).not.toBeVisible();

    await user.selectOptions(form.getByLabelText('Level'), '5');
    await user.click(form.getByLabelText('Highlight'));
    await user.click(form.getByRole('button', { name: /^More details \(1 filled in\)/ }));
    await user.type(form.getByLabelText('Last used'), '2026');
    // Another device changes another skill meanwhile: it stays.
    const react = api.profile.skills.find((skill) => skill.skill.name === 'React');
    if (react) {
      react.level = 5;
    }
    await user.click(form.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('"C#" saved.')).toBeVisible();
    expect(screen.queryByRole('form')).toBeNull();
    expect(sent('PUT', '/api/v1/profile/skills')[0]?.body).toEqual({
      skills: [
        expect.objectContaining({
          skillId: 'skill-csharp',
          level: 5,
          yearsOfExperience: 6,
          lastUsedYear: 2026,
          isHighlighted: true,
          note: 'Since .NET 5',
        }),
        expect.objectContaining({ skillId: 'skill-react', level: 5 }),
      ],
    });
    expect(screen.getByRole('button', { name: 'Edit C#' })).toHaveFocus();
  });

  it('takes a skill off the list only after the user confirms', async () => {
    const user = userEvent.setup();
    api.seedSkill('react');
    await open('skills');

    await user.click(screen.getByRole('button', { name: 'Edit React' }));
    confirm.mockReturnValueOnce(false);
    await user.click(screen.getByRole('button', { name: 'Remove from the list' }));
    expect(sent('PUT', '/api/v1/profile/skills')).toHaveLength(0);

    await user.click(screen.getByRole('button', { name: 'Remove from the list' }));
    expect(await screen.findByText(/No skills yet/)).toBeVisible();
    expect(sent('PUT', '/api/v1/profile/skills')[0]?.body).toEqual({ skills: [] });
    expect(screen.getByLabelText('Add a skill')).toHaveFocus();
  });

  it('asks before a changed form is left, by Cancel or for another section', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'Developer', company: 'Acme' });
    await open('experiences');
    const edit = () => screen.getByRole('button', { name: 'Edit Developer — Acme' });

    // Nothing changed: nothing to ask.
    await user.click(edit());
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(confirm).not.toHaveBeenCalled();

    await user.click(edit());
    await user.type(screen.getByLabelText(/Position/), ' II');
    confirm.mockReturnValue(false);
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await user.click(screen.getByRole('link', { name: 'Projects' }));
    await waitFor(() => {
      expect(confirm).toHaveBeenCalledTimes(2);
    });
    expect(screen.getByLabelText(/Position/)).toHaveValue('Developer II');

    confirm.mockReturnValue(true);
    await user.click(screen.getByRole('link', { name: 'Projects' }));
    expect(await screen.findByText('No projects yet.')).toBeVisible();
    expect(sent('PUT', '/api/v1/profile/experiences/experience-1')).toHaveLength(0);
  });

  it('asks nothing once the form is saved', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'Developer', company: 'Acme' });
    await open('experiences&open=new');

    await user.type(screen.getByLabelText(/Position/), 'Tester');
    await user.type(screen.getByLabelText(/Company/), 'Initech');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('heading', { name: 'Tester — Initech' })).toBeVisible();
    await user.click(screen.getByRole('link', { name: 'Projects' }));
    expect(await screen.findByText('No projects yet.')).toBeVisible();
    expect(confirm).not.toHaveBeenCalled();
  });

  it('folds the optional fields, says how many are filled in and remembers the choice', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'Developer', company: 'Acme', location: 'Łódź', tech: 'C#' });
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Edit Developer — Acme' }));
    expect(screen.getByLabelText('Technologies')).not.toBeVisible();
    await user.click(screen.getByRole('button', { name: /^More details \(2 filled in\)/ }));
    expect(screen.getByLabelText('Technologies')).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await user.click(screen.getByRole('button', { name: 'Add position' }));
    expect(screen.getByLabelText('Technologies')).toBeVisible();
  });

  it('has one way to add from a file or GitHub, and a tab for proposals only while some wait', async () => {
    const user = userEvent.setup();
    await open('projects');

    expect(screen.queryByRole('button', { name: 'Add from GitHub' })).toBeNull();
    expect(screen.queryByRole('link', { name: /^Proposals \(/ })).toBeNull();
    await user.click(screen.getByRole('link', { name: 'Add from a file or GitHub' }));

    expect(
      await screen.findByRole('heading', { name: 'Add from a file or GitHub', level: 2 }),
    ).toBeVisible();
    for (const name of [
      'Add from your CV or LinkedIn profile (PDF)',
      'Add from GitHub',
      'Import from CVMaker',
    ]) {
      expect(screen.getByRole('button', { name })).toHaveAttribute('aria-expanded', 'false');
    }

    // Folding keeps what was typed.
    await user.click(screen.getByRole('button', { name: 'Add from GitHub' }));
    await user.type(screen.getByLabelText('GitHub account'), 'ada');
    await user.click(screen.getByRole('button', { name: 'Add from GitHub' }));
    expect(screen.getByLabelText('GitHub account')).not.toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Add from GitHub' }));
    expect(screen.getByLabelText('GitHub account')).toHaveValue('ada');

    // What was saved automatically is still reachable without a waiting proposal.
    await user.click(screen.getByRole('link', { name: /^Proposals to review \(0\)/ }));
    expect(await screen.findByRole('heading', { name: 'Profile proposals' })).toBeVisible();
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

    await more(user, 'Second — B');
    await user.click(screen.getByRole('menuitem', { name: 'Move up' }));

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
    expect(screen.getByRole('button', { name: 'More: Second — B' })).toHaveFocus();
    await more(user, 'Second — B');
    // The first one cannot go higher; down is free again once the order is saved.
    await waitFor(() => {
      expect(screen.getByRole('menuitem', { name: 'Move down' })).toHaveAttribute(
        'aria-disabled',
        'false',
      );
    });
    expect(screen.getByRole('menuitem', { name: 'Move up' })).toHaveAttribute(
      'aria-disabled',
      'true',
    );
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

    await more(user, 'English');
    await user.click(screen.getByRole('menuitem', { name: 'Delete' }));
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
    await open('import&open=cvmaker');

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

  it('sends only the library parts of a CVMaker file, never personal data or the photo', async () => {
    const user = userEvent.setup();
    await open('import&open=cvmaker');

    const experience = [{ role: 'Developer', company: 'Acme', description: '- Built things' }];
    const cv = {
      settings: { lang: 'pl', template: 'awesome', accent: '#123456' },
      personal: {
        fullName: 'Ada Lovelace',
        email: 'ada@example.com',
        phone: '+48 600 000 000',
        photo: 'data:image/png;base64,AAAA',
      },
      summary: 'About me',
      experience,
      skills: 'Languages: C#',
      interests: 'Chess',
      consent: 'I agree…',
    };
    await user.upload(
      screen.getByLabelText('CVMaker JSON file'),
      new File([JSON.stringify(cv)], 'cv.json', { type: 'application/json' }),
    );
    await user.click(screen.getByRole('button', { name: 'Import' }));

    expect(await screen.findByText('Import finished.')).toBeVisible();
    expect(sent('POST', '/api/v1/profile/import-cvmaker')[0]?.body).toEqual({
      settings: { lang: 'pl' },
      experience,
      skills: 'Languages: C#',
    });
  });

  it('refuses files that are not a CVMaker object or too large, and stops when replace is cancelled', async () => {
    const user = userEvent.setup();
    await open('import&open=cvmaker');
    const input = screen.getByLabelText('CVMaker JSON file');
    const tryFile = async (file: File) => {
      await user.upload(input, file);
      await user.click(screen.getByRole('button', { name: 'Import' }));
    };

    for (const text of ['[]', 'null', '123']) {
      await tryFile(new File([text], 'cv.json', { type: 'application/json' }));
      expect(await screen.findByRole('alert')).toHaveTextContent(
        'This is not a CVMaker JSON file.',
      );
    }

    await tryFile(new File([new Uint8Array(5 * 1024 * 1024 + 1)], 'big.json'));
    expect(await screen.findByRole('alert')).toHaveTextContent('The file is larger than 5 MB.');

    confirm.mockReturnValue(false);
    await user.click(screen.getByLabelText('Replace the current library'));
    await tryFile(new File(['{"experience":[]}'], 'cv.json', { type: 'application/json' }));
    expect(confirm).toHaveBeenCalledOnce();
    expect(sent('POST', '/api/v1/profile/import-cvmaker')).toHaveLength(0);
  });

  it('offers a new skill only once the catalogue was searched for exactly what was typed', async () => {
    const user = userEvent.setup();
    await open('skills');

    await user.type(screen.getByLabelText('Add a skill'), 'React');
    // Still waiting for the search: React is in the catalogue, so it must not be added as new.
    expect(screen.queryByRole('button', { name: 'Add "React" as a new skill' })).toBeNull();

    expect(await screen.findByRole('button', { name: 'Add React (Frontend)' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Add "React" as a new skill' })).toBeNull();
  });

  it('does not add an alias of a listed skill as a new skill', async () => {
    const user = userEvent.setup();
    api.seedSkill('kubernetes');
    await open('skills');

    await user.type(screen.getByLabelText('Add a skill'), 'k8s');

    expect(await screen.findByText('Already on your list: Kubernetes.')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Add "k8s" as a new skill' })).toBeNull();
  });

  it('says so when the API merged a new name into a skill already on the list', async () => {
    const user = userEvent.setup();
    api.seedSkill('kubernetes');
    // Without the catalogue the page cannot tell that "k8s" is Kubernetes; the API can.
    api.failSearch = 500;
    await open('skills');

    await user.type(screen.getByLabelText('Add a skill'), 'k8s{Enter}');
    await user.click(await screen.findByRole('button', { name: 'Add "k8s" as a new skill' }));

    expect(await screen.findByText('"k8s" is already on your list.')).toBeVisible();
    expect(
      within(screen.getByRole('list', { name: 'Cloud & DevOps' })).getAllByRole('listitem'),
    ).toHaveLength(1);
  });

  it('checks the precision of years and the year, and moves to the first invalid field', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp');
    await open('skills');

    await user.click(screen.getByRole('button', { name: 'Edit C#' }));
    const years = screen.getByLabelText('Years');
    await user.type(years, '2,25');
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await user.type(screen.getByLabelText('Last used'), '1960');
    await user.click(screen.getByRole('button', { name: /^More details/ }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(years).toHaveFocus();
    expect(years).toHaveAccessibleDescription('At most one decimal place, e.g. 2.5.');
    // The folded field with an error is shown.
    expect(screen.getByLabelText('Last used')).toBeVisible();
    expect(screen.getByLabelText('Last used')).toHaveAccessibleDescription(
      'A year between 1970 and 2100.',
    );
    expect(sent('PUT', '/api/v1/profile/skills')).toHaveLength(0);

    await user.clear(years);
    await user.type(years, '2,5');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(screen.getByLabelText('Last used')).toHaveFocus();
    await user.clear(screen.getByLabelText('Last used'));
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('"C#" saved.')).toBeVisible();
    expect(sent('PUT', '/api/v1/profile/skills')[0]?.body).toEqual({
      skills: [expect.objectContaining({ yearsOfExperience: 2.5, lastUsedYear: null })],
    });
  });

  it('shows the API error when a skill is no longer in the catalogue', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp');
    server.use(
      http.put('*/api/v1/profile/skills', () =>
        HttpResponse.json(
          { status: 400, title: 'skill_not_found', code: 'skill_not_found' },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    await open('skills');

    await user.click(screen.getByRole('button', { name: 'Edit C#' }));
    await user.selectOptions(screen.getByLabelText('Level'), '3');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(
      await screen.findByText(
        'This skill is no longer in the catalogue. Remove it and add it again.',
      ),
    ).toBeVisible();
    expect(screen.getByLabelText('Level')).toHaveValue('3');
  });

  it('locks the list while an entry is edited, so a reorder cannot write old values back', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'First', company: 'A' });
    api.seedExperience({ role: 'Second', company: 'B' });
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Edit First — A' }));
    await more(user, 'Second — B');

    for (const name of ['Move up', 'Delete']) {
      const entry = screen.getByRole('menuitem', { name });
      expect(entry).toHaveAttribute('aria-disabled', 'true');
      await user.click(entry);
    }
    expect(confirm).not.toHaveBeenCalled();
    expect(api.requests.some((r) => r.method === 'PUT')).toBe(false);
    expect(screen.getByRole('button', { name: 'Edit Second — B' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Add position' })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await more(user, 'Second — B');
    expect(screen.getByRole('menuitem', { name: 'Move up' })).toHaveAttribute(
      'aria-disabled',
      'false',
    );
  });

  it('gives the keyboard focus back after saving, cancelling and deleting', async () => {
    const user = userEvent.setup();
    api.seedExperience({ role: 'First', company: 'A' });
    api.seedExperience({ role: 'Second', company: 'B' });
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Edit First — A' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Edit First — A' })).toHaveFocus();
    });

    await user.click(screen.getByRole('button', { name: 'Edit Second — B' }));
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('button', { name: 'Edit Second — B' })).toHaveFocus();

    await user.click(screen.getByRole('button', { name: 'Add position' }));
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.getByRole('button', { name: 'Add position' })).toHaveFocus();

    await more(user, 'First — A');
    await user.click(screen.getByRole('menuitem', { name: 'Delete' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Edit Second — B' })).toHaveFocus();
    });
    await more(user, 'Second — B');
    await user.click(screen.getByRole('menuitem', { name: 'Delete' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Add position' })).toHaveFocus();
    });
  });

  it('moves the focus to the bullets when a position has more than the API accepts', async () => {
    const user = userEvent.setup();
    const bullets = Array.from({ length: 31 }, (_, i) => ({
      id: null,
      textPl: null,
      textEn: `Fact ${String(i + 1)}`,
    }));
    api.seedExperience({ role: 'Developer', company: 'Acme', bullets });
    await open('experiences');

    await user.click(screen.getByRole('button', { name: 'Edit Developer — Acme' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    const group = screen.getByRole('group', { name: 'Achievement bullets' });
    expect(group).toHaveFocus();
    expect(group).toHaveAccessibleDescription('At most 30.');
    expect(sent('PUT', '/api/v1/profile/experiences/experience-32')).toHaveLength(0);
  });

  it('keeps the bullet IDs and stored dates of positions when they are reordered', async () => {
    const user = userEvent.setup();
    const first = api.seedExperience({
      role: 'First',
      company: 'A',
      startDate: '2021-03-01',
      endDate: '2023-06-30',
      bullets: [
        { id: null, textPl: 'Punkt', textEn: 'Bullet' },
        { id: null, textPl: null, textEn: 'Only English' },
      ],
    });
    api.seedExperience({ role: 'Second', company: 'B' });
    await open('experiences');

    await more(user, 'Second — B');
    await user.click(screen.getByRole('menuitem', { name: 'Move up' }));

    await waitFor(() => {
      expect(sent('PUT', `/api/v1/profile/experiences/${first.id}`)).toHaveLength(1);
    });
    expect(sent('PUT', `/api/v1/profile/experiences/${first.id}`)[0]?.body).toMatchObject({
      sortOrder: 1,
      startDate: '2021-03-01',
      endDate: '2023-06-30',
      bullets: first.bullets.map((b) => ({ id: b.id, textPl: b.textPl, textEn: b.textEn })),
    });
  });

  it('reports a reorder that fails half way and shows the order the API holds', async () => {
    const user = userEvent.setup();
    const first = api.seedExperience({ role: 'First', company: 'A' });
    api.seedExperience({ role: 'Second', company: 'B' });
    api.failUpdatesFor.set(first.id, 500);
    await open('experiences');
    const loads = () => sent('GET', '/api/v1/profile').length;
    const before = loads();

    await more(user, 'Second — B');
    await user.click(screen.getByRole('menuitem', { name: 'Move up' }));

    expect(
      await screen.findByText('Something went wrong on the server. Try again later.'),
    ).toBeVisible();
    await waitFor(() => {
      expect(loads()).toBeGreaterThan(before);
    });
  });

  it('says so when the entry was deleted elsewhere', async () => {
    const user = userEvent.setup();
    const job = api.seedExperience({ role: 'Developer', company: 'Acme' });
    await open('experiences');
    api.profile.experiences = api.profile.experiences.filter((e) => e.id !== job.id);

    await user.click(screen.getByRole('button', { name: 'Edit Developer — Acme' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'This position no longer exists. Reload the page.',
    );
  });

  it('adds a certificate with an expiry date and an education entry', async () => {
    const user = userEvent.setup();
    await open('certifications');

    await user.click(screen.getByRole('button', { name: 'Add certificate' }));
    let form = screen.getByRole('form', { name: 'New certificate' });
    await user.type(within(form).getByLabelText(/Certificate/), 'AZ-204');
    await user.type(within(form).getByLabelText('Issuer'), 'Microsoft');
    await user.click(within(form).getByRole('button', { name: /^More details/ }));
    await user.type(within(form).getByLabelText('Expires'), '2027-05-31');
    await user.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('heading', { name: 'AZ-204' })).toBeVisible();
    expect(sent('POST', '/api/v1/profile/certifications')[0]?.body).toEqual({
      name: 'AZ-204',
      issuer: 'Microsoft',
      date: null,
      credentialUrl: null,
      expiresAt: '2027-05-31',
      sortOrder: 0,
    });

    await user.click(screen.getByRole('link', { name: 'Education' }));
    await user.click(await screen.findByRole('button', { name: 'Add education' }));
    form = screen.getByRole('form', { name: 'New education' });
    await user.type(within(form).getByLabelText(/Degree or course/), 'Computer Science');
    await user.type(within(form).getByLabelText('School'), 'Warsaw University of Technology');
    await user.type(within(form).getByLabelText('From (e.g. 03.2021)'), '2015');
    await user.click(within(form).getByRole('button', { name: 'Save' }));
    expect(await screen.findByRole('heading', { name: 'Computer Science' })).toBeVisible();
    expect(sent('POST', '/api/v1/profile/educations')[0]?.body).toMatchObject({
      degree: 'Computer Science',
      school: 'Warsaw University of Technology',
      start: '2015',
      sortOrder: 0,
    });
  });
});
