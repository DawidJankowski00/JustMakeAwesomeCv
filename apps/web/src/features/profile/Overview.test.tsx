import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { FakeProfileApi } from '../../test/fakeProfileApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { expiryOf, groupSkills, localDay, matches } from './overview';
import type { UserSkill } from './api';

describe('the overview rules', () => {
  const skill = (name: string, category: string, fields: Partial<UserSkill> = {}): UserSkill => ({
    id: name,
    skill: { id: name, slug: name, name, category, isApproved: true },
    level: null,
    yearsOfExperience: null,
    lastUsedYear: null,
    isHighlighted: false,
    note: null,
    ...fields,
  });

  it('groups skills by category in the order of the CV, the highlighted and best known first', () => {
    const groups = groupSkills([
      skill('Own', 'weird'),
      skill('Git', 'tools'),
      skill('Docker', 'devops', { level: 3 }),
      skill('Ansible', 'devops', { level: 3 }),
      skill('Kubernetes', 'devops', { level: 5 }),
      skill('Helm', 'devops', { isHighlighted: true }),
      skill('C#', 'lang'),
    ]);

    expect(groups.map((g) => [g.category, g.skills.map((s) => s.skill.name)])).toEqual([
      ['lang', ['C#']],
      ['devops', ['Helm', 'Kubernetes', 'Ansible', 'Docker']],
      ['tools', ['Git']],
      ['weird', ['Own']],
    ]);
  });

  it('matches every word, in any case and without diacritics', () => {
    expect(matches('lodz gdansk', ['Łódź', 'Gdańsk'])).toBe(true);
    expect(matches('ŁÓDŹ', ['lodz'])).toBe(true);
    expect(matches('lodz warszawa', ['Łódź', 'Gdańsk'])).toBe(false);
    expect(matches('  ', [])).toBe(true);
    expect(matches('a', [null, undefined])).toBe(false);
  });

  it('takes a certificate as valid through its last day', () => {
    expect(expiryOf({ expiresAt: null }, '2026-11-25')).toBe('none');
    expect(expiryOf({ expiresAt: '2026-11-25' }, '2026-11-25')).toBe('valid');
    expect(expiryOf({ expiresAt: '2026-11-24' }, '2026-11-25')).toBe('expired');
    expect(localDay(new Date(2026, 0, 5, 23, 59))).toBe('2026-01-05');
    // Just after midnight it is already the next day here, whatever the day in UTC.
    expect(localDay(new Date(2026, 0, 5, 0, 1))).toBe('2026-01-05');
  });
});

// Lazy routes load slowly on a cold CI runner.
describe('the overview of My skills', { timeout: 20_000 }, () => {
  let api: FakeProfileApi;

  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    api = new FakeProfileApi();
    server.use(...api.handlers());
    fakeAuth();
  });

  const open = async (path = '/profile') => {
    await renderApp(path);
    await screen.findByLabelText('Find in everything', undefined, { timeout: 10_000 });
  };
  const card = (name: string | RegExp) => within(screen.getByRole('region', { name }));
  const puts = () =>
    api.requests.filter((r) => r.method === 'PUT' && r.url.pathname === '/api/v1/profile/skills');
  const seedCertificate = (name: string, expiresAt: string | null = null) => {
    api.profile.certifications.push({
      id: `certificate-${name}`,
      name,
      issuer: 'Microsoft',
      date: '2024',
      credentialUrl: null,
      expiresAt,
      sortOrder: api.profile.certifications.length,
    });
  };

  it('is the first page and shows every section with its count', async () => {
    api.seedSkill('csharp', { level: 5, yearsOfExperience: 2.5, isHighlighted: true });
    api.seedSkill('kubernetes');
    api.seedExperience({ role: 'Developer', company: 'Acme', start: '2021', end: 'now' });
    seedCertificate('AZ-204');
    api.profile.languages.push({ id: 'l1', name: 'English', level: 'Fluent', sortOrder: 0 });
    await open();

    expect(screen.getByRole('heading', { level: 1, name: 'My skills' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'My skills' })).toHaveAttribute('aria-current', 'page');
    expect(screen.getByRole('link', { name: 'Overview' })).toHaveAttribute('aria-current', 'page');
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual([
      'Skills (2)',
      'Certificates (1)',
      'Education (0)',
      'Languages (1)',
      'Projects (0)',
      'Experience (1)',
    ]);
    const languages = within(screen.getByRole('list', { name: 'Languages' }));
    expect(languages.getByText('C#').closest('li')).toHaveTextContent(
      'C# ★ (highlighted)5 — expert · years: 2.5',
    );
    expect(screen.getByRole('heading', { level: 3, name: 'Cloud & DevOps (1)' })).toBeVisible();
    expect(card(/^Experience/).getByText('2021–now')).toBeVisible();
    expect(card(/^Languages/).getByText(/Fluent/)).toBeVisible();
    expect(card(/^Projects/).getByText('No projects yet.')).toBeVisible();
  });

  it('marks certificates that are past their date', async () => {
    seedCertificate('Old', '2000-01-01');
    seedCertificate('Current', '2999-12-31');
    seedCertificate('Forever');
    await open();

    const certificates = card(/^Certificates/);
    expect(certificates.getByText('expired 2000-01-01')).toBeVisible();
    expect(certificates.getByText('valid until 2999-12-31')).toBeVisible();
    expect(certificates.getByText('Forever').closest('li')).toHaveTextContent(
      /^ForeverMicrosoft · 2024$/,
    );
  });

  it('filters every section and shows the bullet it found', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp', { note: 'Łódź team' });
    api.seedSkill('react');
    seedCertificate('AZ-204');
    api.seedExperience({
      role: 'Developer',
      company: 'Acme',
      bullets: [
        { id: null, textPl: 'Zespół w Łodzi', textEn: 'Team in Lodz' },
        { id: null, textPl: 'Inny punkt', textEn: null },
      ],
    });
    await open();

    await user.type(screen.getByLabelText('Find in everything'), 'lodz');

    expect(screen.getByText('Found: 2.')).toBeVisible();
    expect(screen.getByRole('heading', { level: 2, name: 'Skills (1 of 2)' })).toBeVisible();
    expect(screen.getByText('C#')).toBeVisible();
    expect(screen.queryByText('React')).toBeNull();
    expect(screen.queryByRole('region', { name: /^Certificates/ })).toBeNull();
    expect(card(/^Experience/).getByText('Team in Lodz')).toBeVisible();
    expect(screen.queryByText('Inny punkt')).toBeNull();

    await user.clear(screen.getByLabelText('Find in everything'));
    await user.type(screen.getByLabelText('Find in everything'), 'certificates');
    expect(card(/^Certificates/).getByText('AZ-204')).toBeVisible();
    expect(screen.queryByRole('region', { name: /^Skills/ })).toBeNull();

    await user.type(screen.getByLabelText('Find in everything'), ' zzz');
    expect(screen.getByText('Nothing matches.')).toBeVisible();
    // No section card is left (the panel of missing languages is not a section).
    expect(
      screen.queryAllByRole('region', { name: (name) => name !== 'Missing languages' }),
    ).toHaveLength(0);
  });

  it('adds a skill found by its alias and saves it at once', async () => {
    const user = userEvent.setup();
    api.seedSkill('csharp', { level: 4, note: 'kept' });
    await open();

    await user.type(screen.getByLabelText('Add a skill'), 'k8s');
    await user.click(
      await screen.findByRole('button', { name: 'Add Kubernetes (Cloud & DevOps)' }),
    );

    expect(await screen.findByText('"Kubernetes" added.')).toBeVisible();
    expect(screen.getByRole('heading', { level: 2, name: 'Skills (2)' })).toBeVisible();
    expect(puts().at(-1)?.body).toEqual({
      skills: [
        expect.objectContaining({ skillId: 'skill-csharp', level: 4, note: 'kept' }),
        expect.objectContaining({ skillId: 'skill-kubernetes', level: null }),
      ],
    });
    expect(screen.getByLabelText('Add a skill')).toHaveValue('');
  });

  it('never drops a skill added elsewhere meanwhile', async () => {
    const user = userEvent.setup();
    await open();
    api.seedSkill('react', { level: 3 });

    await user.type(screen.getByLabelText('Add a skill'), 'ts');
    await user.click(await screen.findByRole('button', { name: /^Add TypeScript/ }));

    expect(await screen.findByText('"TypeScript" added.')).toBeVisible();
    expect(api.profile.skills.map((s) => [s.skill.name, s.level])).toEqual([
      ['React', 3],
      ['TypeScript', null],
    ]);
    expect(screen.getByText('React')).toBeVisible();
  });

  it('says when the skill is on the list already', async () => {
    const user = userEvent.setup();
    await open();
    await user.type(screen.getByLabelText('Add a skill'), 'ts');
    const add = await screen.findByRole('button', { name: /^Add TypeScript/ });
    api.seedSkill('typescript', { level: 5 });
    await user.click(add);

    expect(await screen.findByText('"TypeScript" is already on your list.')).toBeVisible();
    expect(puts()).toHaveLength(0);
    expect(api.profile.skills[0]?.level).toBe(5);

    // A new name the API merges into a known skill adds nothing either.
    api.failSearch = 500;
    await user.type(screen.getByLabelText('Add a skill'), 'typescript ');
    await user.clear(screen.getByLabelText('Add a skill'));
    await user.type(screen.getByLabelText('Add a skill'), 'reactjs');
    api.seedSkill('react');
    await user.click(await screen.findByRole('button', { name: 'Add "reactjs" as a new skill' }));
    expect(await screen.findByText('"reactjs" is already on your list.')).toBeVisible();
  });

  it('reports a failed addition', async () => {
    const user = userEvent.setup();
    server.use(
      http.put('*/api/v1/profile/skills', () =>
        HttpResponse.json(
          { status: 400, title: 'x', code: 'skill_not_found' },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    await open();
    await user.type(screen.getByLabelText('Add a skill'), 'ts');
    await user.click(await screen.findByRole('button', { name: /^Add TypeScript/ }));

    expect(
      await screen.findByText(
        'This skill is no longer in the catalogue. Remove it and add it again.',
      ),
    ).toBeVisible();
  });

  it('opens the form of an entry, and leaves it behind when it is closed', async () => {
    const user = userEvent.setup();
    seedCertificate('AZ-204');
    const router = await renderApp('/profile');

    await user.click(await screen.findByRole('link', { name: 'Edit AZ-204' }, { timeout: 10_000 }));
    const form = await screen.findByRole('form', { name: 'Edit: AZ-204' });
    expect(router.state.location.search).toEqual({
      section: 'certifications',
      open: 'certificate-AZ-204',
    });

    await user.click(within(form).getByRole('button', { name: 'Cancel' }));
    await waitFor(() => {
      expect(router.state.location.search).toEqual({ section: 'certifications' });
    });
    expect(screen.queryByRole('form')).toBeNull();
    expect(screen.getByRole('heading', { level: 3, name: 'AZ-204' })).toBeVisible();
  });

  it('opens the form of a new entry', async () => {
    const user = userEvent.setup();
    await open();

    await user.click(screen.getByRole('link', { name: 'Add language' }));

    expect(await screen.findByRole('form', { name: 'New language' })).toBeVisible();
  });

  it('opens nothing for an entry that is gone', async () => {
    await renderApp('/profile?section=languages&open=gone');

    expect(
      await screen.findByText('No languages yet.', undefined, { timeout: 10_000 }),
    ).toBeVisible();
    expect(screen.queryByRole('form')).toBeNull();
  });

  it('keeps the addresses of the sections', async () => {
    await renderApp('/profile?section=skills');

    expect(
      await screen.findByRole('heading', { level: 2, name: 'Skills' }, { timeout: 10_000 }),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Save skills' })).toBeVisible();
  });
});
