import type { Schemas } from '@jmac/api-client';
import { http, HttpResponse, type JsonBodyType } from 'msw';

type Profile = Schemas['ProfileResponse'];
type CatalogSkill = Schemas['SkillResponse'];
type UserSkillRequest = Schemas['UserSkillRequest'];
type ExperienceRequest = Schemas['ExperienceRequest'];
type ProjectRequest = Schemas['ProjectRequest'];

const problem = (status: number, code: string) =>
  HttpResponse.json(
    { status, title: code, code },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );

/** Part of the seeded catalogue, with the aliases the real API resolves. */
const CATALOG: (CatalogSkill & { aliases: string[] })[] = [
  ['csharp', 'C#', 'lang', ['c#', 'csharp']],
  ['typescript', 'TypeScript', 'lang', ['typescript', 'ts']],
  ['kubernetes', 'Kubernetes', 'devops', ['kubernetes', 'k8s']],
  ['aspnet-core', 'ASP.NET Core', 'backend', ['asp.net core', 'asp.net']],
  ['react', 'React', 'frontend', ['react', 'reactjs']],
].map(([slug, name, category, aliases]) => ({
  id: `skill-${slug as string}`,
  slug: slug as string,
  name: name as string,
  category: category as string,
  isApproved: true,
  aliases: aliases as string[],
}));

/** A catalogue entry as the API returns it (without the aliases used for searching). */
const toSkill = ({ id, slug, name, category, isApproved }: CatalogSkill): CatalogSkill => ({
  id,
  slug,
  name,
  category,
  isApproved,
});

type EntryKind = 'experiences' | 'projects' | 'certifications' | 'educations' | 'languages';

/**
 * In-memory fake of the profile library endpoints (catalogue search with aliases, the whole-list
 * skill replacement, entries with child rows that keep their IDs, CVMaker import), for screen tests.
 */
export class FakeProfileApi {
  readonly catalog = CATALOG.map(toSkill);
  profile: Profile = {
    skills: [],
    experiences: [],
    projects: [],
    certifications: [],
    educations: [],
    languages: [],
  };

  readonly requests: { method: string; url: URL; body: unknown }[] = [];
  /** Entry updates fail with this status when set. */
  failUpdates: number | null = null;
  /** Updates of these entries fail with the given status (e.g. the second step of a reorder). */
  readonly failUpdatesFor = new Map<string, number>();
  /** The catalogue search fails with this status when set. */
  failSearch: number | null = null;
  private nextId = 1;

  private id(prefix: string) {
    return `${prefix}-${String(this.nextId++)}`;
  }

  private async record(request: Request) {
    const text =
      request.method === 'GET' || request.method === 'DELETE' ? '' : await request.text();
    const body: unknown = text ? JSON.parse(text) : null;
    this.requests.push({ method: request.method, url: new URL(request.url), body });
    return body;
  }

  seedSkill(slug: string, fields: Partial<Schemas['UserSkillResponse']> = {}) {
    const skill = this.catalog.find((s) => s.slug === slug);
    if (!skill) throw new Error(slug);
    this.profile.skills.push({
      id: this.id('user-skill'),
      skill,
      level: null,
      yearsOfExperience: null,
      lastUsedYear: null,
      isHighlighted: false,
      note: null,
      ...fields,
    });
  }

  seedExperience(request: Partial<ExperienceRequest> & { role: string; company: string }) {
    return this.saveExperience(null, {
      location: null,
      start: null,
      end: null,
      startDate: null,
      endDate: null,
      summary: null,
      tech: null,
      sortOrder: this.profile.experiences.length,
      bullets: [],
      ...request,
    });
  }

  seedProject(request: Partial<ProjectRequest> & { name: string }) {
    return this.saveProject(null, {
      link: null,
      descriptionPl: null,
      descriptionEn: null,
      tech: null,
      isPublic: false,
      sortOrder: this.profile.projects.length,
      elements: [],
      ...request,
    });
  }

  private saveExperience(id: string | null, body: ExperienceRequest) {
    const entryId = id ?? this.id('experience');
    const saved: Schemas['ExperienceResponse'] = {
      id: entryId,
      role: body.role,
      company: body.company,
      location: body.location,
      start: body.start,
      end: body.end,
      startDate: body.startDate,
      endDate: body.endDate,
      summary: body.summary,
      tech: body.tech,
      sortOrder: body.sortOrder,
      bullets: body.bullets.map((bullet, index) => ({
        id: bullet.id ?? this.id('bullet'),
        textPl: bullet.textPl,
        textEn: bullet.textEn,
        sortOrder: index,
      })),
    };
    this.put('experiences', saved);
    return saved;
  }

  private saveProject(id: string | null, body: ProjectRequest) {
    const saved: Schemas['ProjectResponse'] = {
      id: id ?? this.id('project'),
      name: body.name,
      link: body.link,
      descriptionPl: body.descriptionPl,
      descriptionEn: body.descriptionEn,
      tech: body.tech,
      isPublic: body.isPublic,
      sortOrder: body.sortOrder,
      elements: body.elements.map((element, index) => ({
        id: element.id ?? this.id('element'),
        textPl: element.textPl,
        textEn: element.textEn,
        kind: element.kind ?? 'Feature',
        sortOrder: index,
      })),
    };
    this.put('projects', saved);
    return saved;
  }

  private put(kind: EntryKind, saved: { id: string; sortOrder: number }) {
    const list = this.profile[kind] as { id: string; sortOrder: number }[];
    const next = list.some((entry) => entry.id === saved.id)
      ? list.map((entry) => (entry.id === saved.id ? saved : entry))
      : [...list, saved];
    (this.profile as unknown as Record<EntryKind, unknown[]>)[kind] = next.sort(
      (a, b) => a.sortOrder - b.sortOrder,
    );
  }

  private resolveSkill(item: UserSkillRequest): CatalogSkill | null {
    if (item.skillId) {
      return this.catalog.find((skill) => skill.id === item.skillId) ?? null;
    }

    // Like the API: a name is matched by catalogue name or alias ("k8s" is Kubernetes).
    const name = (item.name ?? '').trim();
    const key = name.toLowerCase();
    const known =
      this.catalog.find((skill) => skill.name.toLowerCase() === key) ??
      this.catalog.find((skill) => CATALOG.find((c) => c.id === skill.id)?.aliases.includes(key));
    if (known) {
      return known;
    }

    const created: CatalogSkill = {
      id: this.id('skill'),
      slug: name.toLowerCase(),
      name,
      category: item.category ?? 'other',
      isApproved: false,
    };
    this.catalog.push(created);
    return created;
  }

  handlers() {
    const entry = (kind: EntryKind, save: (id: string | null, body: never) => JsonBodyType) => [
      http.post(`*/api/v1/profile/${kind}`, async ({ request }) => {
        const body = (await this.record(request)) as never;
        return HttpResponse.json(save(null, body), { status: 201 });
      }),
      http.put(`*/api/v1/profile/${kind}/:id`, async ({ request, params }) => {
        const body = (await this.record(request)) as never;
        const id = String(params.id);
        const failure = this.failUpdates ?? this.failUpdatesFor.get(id);
        if (failure) {
          return problem(failure, 'http_500');
        }

        if (!(this.profile[kind] as { id: string }[]).some((e) => e.id === id)) {
          return problem(404, `${kind.slice(0, -1)}_not_found`);
        }

        return HttpResponse.json(save(id, body));
      }),
      http.delete(`*/api/v1/profile/${kind}/:id`, async ({ request, params }) => {
        await this.record(request);
        const list = this.profile[kind] as { id: string }[];
        (this.profile as unknown as Record<EntryKind, unknown[]>)[kind] = list.filter(
          (e) => e.id !== params.id,
        );
        return new HttpResponse(null, { status: 204 });
      }),
    ];

    const simple =
      (kind: EntryKind, prefix: string) =>
      (id: string | null, body: Record<string, unknown> & { sortOrder: number }) => {
        const saved = { ...body, id: id ?? this.id(prefix) };
        this.put(kind, saved);
        return saved;
      };

    return [
      http.get('*/api/v1/profile', async ({ request }) => {
        await this.record(request);
        return HttpResponse.json(this.profile);
      }),

      http.get('*/api/v1/skills/search', async ({ request }) => {
        await this.record(request);
        if (this.failSearch) {
          return problem(this.failSearch, 'http_500');
        }

        const q = (new URL(request.url).searchParams.get('q') ?? '').trim().toLowerCase();
        const found = CATALOG.filter((skill) => skill.aliases.some((alias) => alias.startsWith(q)))
          .map(toSkill)
          .concat(this.catalog.filter((s) => !s.isApproved && s.name.toLowerCase().startsWith(q)));
        return HttpResponse.json(found);
      }),

      http.put('*/api/v1/profile/skills', async ({ request }) => {
        const body = (await this.record(request)) as { skills: UserSkillRequest[] };
        const skills: Schemas['UserSkillResponse'][] = [];
        for (const item of body.skills) {
          const skill = this.resolveSkill(item);
          if (!skill) {
            return problem(400, 'skill_not_found');
          }

          // Like the API: a second row for the same skill is dropped.
          if (skills.some((s) => s.skill.id === skill.id)) {
            continue;
          }

          const existing = this.profile.skills.find((s) => s.skill.id === skill.id);
          skills.push({
            id: existing?.id ?? this.id('user-skill'),
            skill,
            level: item.level ?? null,
            yearsOfExperience: item.yearsOfExperience ?? null,
            lastUsedYear: item.lastUsedYear ?? null,
            isHighlighted: item.isHighlighted,
            note: item.note ?? null,
          });
        }

        this.profile.skills = skills;
        return HttpResponse.json(skills);
      }),

      ...entry('experiences', (id, body: ExperienceRequest) => this.saveExperience(id, body)),
      ...entry('projects', (id, body: ProjectRequest) => this.saveProject(id, body)),
      ...entry('certifications', simple('certifications', 'certification')),
      ...entry('educations', simple('educations', 'education')),
      ...entry('languages', simple('languages', 'language')),

      http.post('*/api/v1/profile/import-cvmaker', async ({ request }) => {
        const body = (await this.record(request)) as {
          experience?: { role: string; company: string }[];
        };
        if (new URL(request.url).searchParams.get('replace') === 'true') {
          this.profile.experiences = [];
        }

        for (const job of body.experience ?? []) {
          this.seedExperience({ role: job.role, company: job.company });
        }

        return HttpResponse.json({
          experiences: body.experience?.length ?? 0,
          bullets: 0,
          projects: 0,
          projectElements: 0,
          certifications: 0,
          educations: 0,
          languages: 0,
          skills: 0,
          newCatalogSkills: 0,
        });
      }),
    ];
  }
}
