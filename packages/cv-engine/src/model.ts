/**
 * The CV document in the CVMaker JSON schema, plus the editor logic of CVMaker (defaults, merging of
 * imported data, samples, tech-stack presets) as pure functions.
 */

export type Language = 'pl' | 'en';

/** CVMaker-compatible translator: translation, otherwise `fallback`, otherwise the key. */
export type Translate = (key: string, fallback?: string) => string;

export interface Settings {
  template: string;
  accent: string;
  font: string;
  lang: Language;
  showExample: boolean;
  /** 0 = natural length, 1 or 2 = shrink to that many pages. */
  fit: number | string;
  /** Section id → start on a new page. */
  breaks: Record<string, boolean | undefined>;
}

export interface Personal {
  fullName: string;
  title: string;
  email: string;
  phone: string;
  location: string;
  website: string;
  linkedin: string;
  github: string;
  /** Data URL of the photo, or an empty string. */
  photo: string;
}

/** List entries are loosely typed on purpose: CVMaker files may contain any subset of fields. */
export type ListItem = Record<string, string | boolean | undefined>;

export interface Extra {
  disability: boolean;
  disabilityDegree: string;
  other: string;
}

export interface CvState {
  schemaVersion?: number;
  settings: Settings;
  personal: Personal;
  summary: string;
  experience: ListItem[];
  education: ListItem[];
  projects: ListItem[];
  certifications: ListItem[];
  languages: ListItem[];
  skills: string;
  interests: string;
  extra: Extra;
  consent: string;
}

export type ListKey = 'experience' | 'education' | 'projects' | 'certifications' | 'languages';

export interface ListFieldDef {
  key: string;
  /** Translation key of the label. */
  label: string;
  /** Translation key of the placeholder. */
  ph?: string;
  /** Literal placeholder. */
  placeholder?: string;
  type?: 'textarea' | 'select' | 'check';
  options?: readonly string[];
  full?: boolean;
  /** Shows the "+ stack" picker next to the field. */
  presets?: boolean;
}

export interface ListDef {
  key: ListKey;
  fields: ListFieldDef[];
}

export const ACCENTS = [
  '#2f6fed',
  '#0f9d8a',
  '#7c3aed',
  '#e0475b',
  '#ea7a1a',
  '#1f2937',
  '#0e7490',
  '#b45309',
] as const;

export const LANGUAGE_LEVELS = [
  '',
  'Native',
  'Fluent',
  'Advanced',
  'Intermediate',
  'Basic',
] as const;

export const FONTS = [
  { id: 'inter', label: 'Inter' },
  { id: 'plex', label: 'IBM Plex Sans' },
  { id: 'sourcesans', label: 'Source Sans 3' },
  { id: 'jetbrains', label: 'JetBrains Mono' },
  { id: 'mono', label: 'Roboto Mono' },
  { id: 'merriweather', label: 'Merriweather (serif)' },
  { id: 'playfair', label: 'Playfair Display (serif)' },
] as const;

/** Sections a user can push to the next page. */
export const BREAK_SECTIONS = [
  'summary',
  'experience',
  'projects',
  'skills',
  'education',
  'certifications',
  'languages',
  'interests',
  'additional',
] as const;

/** Scales tried by "fit to N pages", largest first. */
export const FIT_STEPS = [0.97, 0.94, 0.91, 0.88, 0.85, 0.82, 0.79, 0.76, 0.73] as const;

export const LISTS: readonly ListDef[] = [
  {
    key: 'experience',
    fields: [
      { key: 'role', label: 'f.role', ph: 'ph.role' },
      { key: 'company', label: 'f.company', ph: 'ph.company' },
      { key: 'start', label: 'f.start', ph: 'ph.start' },
      { key: 'end', label: 'f.end', ph: 'ph.end' },
      { key: 'location', label: 'f.location', ph: 'ph.remote', full: true },
      {
        key: 'description',
        label: 'f.achievements',
        ph: 'ph.achievements',
        type: 'textarea',
        full: true,
      },
      { key: 'tech', label: 'f.tech', ph: 'ph.tech', full: true, presets: true },
      { key: 'pageBreak', label: 'f.pageBreak', type: 'check', full: true },
    ],
  },
  {
    key: 'education',
    fields: [
      { key: 'degree', label: 'f.degree', ph: 'ph.degree' },
      { key: 'school', label: 'f.school', ph: 'ph.school' },
      { key: 'start', label: 'f.start', placeholder: '2016' },
      { key: 'end', label: 'f.end', placeholder: '2020' },
      { key: 'location', label: 'f.location', ph: 'ph.cityCountry', full: true },
      {
        key: 'description',
        label: 'f.description',
        ph: 'ph.eduDesc',
        type: 'textarea',
        full: true,
      },
      { key: 'pageBreak', label: 'f.pageBreak', type: 'check', full: true },
    ],
  },
  {
    key: 'projects',
    fields: [
      { key: 'name', label: 'f.name', ph: 'ph.projName' },
      { key: 'link', label: 'f.link', ph: 'ph.projLink' },
      {
        key: 'description',
        label: 'f.description',
        ph: 'ph.projDesc',
        type: 'textarea',
        full: true,
      },
      { key: 'tech', label: 'f.tech', ph: 'ph.projTech', full: true, presets: true },
      { key: 'pageBreak', label: 'f.pageBreak', type: 'check', full: true },
    ],
  },
  {
    key: 'certifications',
    fields: [
      { key: 'name', label: 'f.name', ph: 'ph.certName', full: true },
      { key: 'issuer', label: 'f.issuer', ph: 'ph.certIssuer' },
      { key: 'date', label: 'f.date', placeholder: '2023' },
      { key: 'pageBreak', label: 'f.pageBreak', type: 'check', full: true },
    ],
  },
  {
    key: 'languages',
    fields: [
      { key: 'name', label: 'f.language', ph: 'ph.langName' },
      { key: 'level', label: 'f.level', type: 'select', options: LANGUAGE_LEVELS },
    ],
  },
];

export const LIST_KEYS: readonly ListKey[] = LISTS.map((list) => list.key);

export const detectLanguage = (navigatorLanguage: string | undefined): Language =>
  /^pl\b/i.test(navigatorLanguage ?? '') ? 'pl' : 'en';

export function emptyState(lang: Language = 'en'): CvState {
  return {
    settings: {
      template: 'awesome',
      accent: ACCENTS[0],
      font: 'inter',
      lang,
      showExample: true,
      fit: 0,
      breaks: {},
    },
    personal: {
      fullName: '',
      title: '',
      email: '',
      phone: '',
      location: '',
      website: '',
      linkedin: '',
      github: '',
      photo: '',
    },
    summary: '',
    experience: [{}],
    education: [{}],
    projects: [],
    certifications: [],
    languages: [],
    skills: '',
    interests: '',
    extra: { disability: false, disabilityDegree: '', other: '' },
    consent: '',
  };
}

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

/** Accent colours are hex colours only: the value ends up in CSS (`background: var(--accent)`). */
export const isAccent = (value: unknown): value is string =>
  typeof value === 'string' && /^#(?:[0-9a-f]{3}|[0-9a-f]{6})$/i.test(value);

export const isFont = (value: unknown): value is string =>
  typeof value === 'string' && FONTS.some((font) => font.id === value);

/** Keeps only the string fields of `value` (own properties, created without the prototype setter). */
const stringFields = (value: unknown): Record<string, string> =>
  isRecord(value)
    ? Object.fromEntries(
        Object.entries(value).filter(
          (entry): entry is [string, string] => typeof entry[1] === 'string',
        ),
      )
    : {};

const textOr = (value: unknown, fallback: string): string =>
  typeof value === 'string' ? value : fallback;

function mergeSettings(base: Settings, value: unknown): Settings {
  const input = isRecord(value) ? value : {};
  const fit = Number(input.fit ?? base.fit);
  const breaks = isRecord(input.breaks)
    ? Object.fromEntries(
        Object.entries(input.breaks).filter(
          (entry): entry is [string, boolean] => typeof entry[1] === 'boolean',
        ),
      )
    : base.breaks;
  return {
    ...input,
    template: textOr(input.template, base.template),
    accent: isAccent(input.accent) ? input.accent : base.accent,
    font: isFont(input.font) ? input.font : base.font,
    lang: input.lang === 'pl' ? 'pl' : input.lang === 'en' ? 'en' : base.lang,
    showExample: typeof input.showExample === 'boolean' ? input.showExample : base.showExample,
    fit: fit === 1 || fit === 2 ? fit : 0,
    breaks,
  };
}

/**
 * Merges loaded or imported data over defaults, like CVMaker: unknown top-level properties are kept,
 * nested objects are merged, lists that are not arrays become empty. Unlike CVMaker, values of the wrong
 * type (imported files and old browser storage are untrusted) fall back to the defaults, so the editor
 * and the templates can rely on the types of `CvState`.
 */
export function mergeState(base: CvState, data: unknown): CvState {
  const input = isRecord(data) ? data : {};
  const extra = isRecord(input.extra) ? input.extra : {};
  const out = { ...base, ...input } as CvState & Record<string, unknown>;
  out.settings = mergeSettings(base.settings, input.settings);
  out.personal = { ...base.personal, ...stringFields(input.personal) };
  out.extra = {
    disability: typeof extra.disability === 'boolean' ? extra.disability : base.extra.disability,
    disabilityDegree: textOr(extra.disabilityDegree, base.extra.disabilityDegree),
    other: textOr(extra.other, base.extra.other),
  };
  for (const key of ['summary', 'skills', 'interests', 'consent'] as const) {
    out[key] = textOr(input[key], base[key]);
  }

  for (const key of LIST_KEYS) {
    const list: unknown = out[key];
    out[key] = Array.isArray(list)
      ? list
          .filter(isRecord)
          .map((item) =>
            Object.fromEntries(
              Object.entries(item).filter(
                (entry): entry is [string, string | boolean] =>
                  typeof entry[1] === 'string' || typeof entry[1] === 'boolean',
              ),
            ),
          )
      : [];
  }

  return out;
}

/** Deep copy for snapshots (saved CVs, export). */
export const cloneState = (state: CvState): CvState => structuredClone(state);

/** Whether the form contains user data (used before overwriting it). */
export const hasContent = (state: CvState): boolean =>
  [state.personal.fullName, state.summary, state.skills].some((value) => value.length > 0) ||
  state.experience.some((item) => Boolean(item.role) || Boolean(item.company));

/** File name base for PDF and JSON exports: "Jane_Doe_CV". */
export function fileBaseName(state: CvState): string {
  const name = (state.personal.fullName || 'my')
    .trim()
    .replace(/[^\p{L}\p{N}\- ]+/gu, '')
    .replace(/\s+/g, '_');
  return `${name}_CV`;
}

/**
 * Accepts only image data URLs for the photo. Imported JSON files are untrusted: anything else (remote
 * URLs, quotes that could break out of the style attribute) is dropped before rendering.
 */
export function sanitizePhoto(photo: unknown): string {
  if (typeof photo !== 'string' || photo.length === 0 || photo.length > 3_000_000) {
    return '';
  }

  return /^data:image\/(?:png|jpe?g|webp|gif);base64,[A-Za-z0-9+/]+=*$/.test(photo) ||
    /^data:image\/svg\+xml,[^'"()\\<>]*$/.test(photo)
    ? photo
    : '';
}

/** Square avatar with initials, so the example shows where a photo goes. */
export function avatar(name: string, color: string): string {
  const initials = name
    .split(/\s+/)
    .map((word) => word[0])
    .filter(Boolean);
  const text = (
    (initials[0] ?? '') + (initials.length > 1 ? (initials[initials.length - 1] ?? '') : '')
  ).toUpperCase();
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><rect width="100" height="100" fill="${color}"/><text x="50" y="50" dy=".35em" text-anchor="middle" font-family="Inter,Arial,sans-serif" font-size="38" font-weight="700" fill="#fff">${text}</text></svg>`;
  return 'data:image/svg+xml,' + encodeURIComponent(svg);
}

const splitItems = (value: string | undefined): string[] =>
  (value ?? '')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);

/** Union of two comma lists, keeping order and ignoring case for duplicates. */
export function mergeList(a: string | undefined, b: string | undefined): string {
  const out = splitItems(a);
  for (const item of splitItems(b)) {
    if (!out.some((existing) => existing.toLowerCase() === item.toLowerCase())) {
      out.push(item);
    }
  }

  return out.join(', ');
}

/** Merges a preset's grouped skills into the skills text ("Category: a, b" per line). */
export function mergeSkills(text: string, groups: Record<string, string[]>, t: Translate): string {
  const pattern = /^([^:,]{1,40}):\s*(.*)$/;
  const order: string[] = [];
  const map = new Map<string, string>();
  let loose = '';
  for (const line of text
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter(Boolean)) {
    const match = pattern.exec(line);
    if (!match) {
      loose = mergeList(loose, line);
      continue;
    }

    const name = (match[1] ?? '').trim();
    if (!map.has(name)) {
      order.push(name);
    }

    map.set(name, mergeList(map.get(name), match[2]));
  }

  for (const [category, items] of Object.entries(groups)) {
    const name = t('cat.' + category);
    if (!map.has(name)) {
      order.push(name);
    }

    map.set(name, mergeList(map.get(name), items.join(', ')));
  }

  const lines = order.map((name) => `${name}: ${map.get(name) ?? ''}`);
  if (loose) {
    lines.push(`${t('cat.other')}: ${loose}`);
  }

  return lines.join('\n');
}

type Sample = Omit<Partial<CvState>, 'personal' | 'extra'> & {
  personal: Partial<Personal>;
  extra?: Partial<Extra>;
};

/** Sample CVs from CVMaker (fictional people). */
export const SAMPLES: Record<Language, (t: Translate) => Sample> = {
  en: () => ({
    personal: {
      fullName: 'Alex Morgan',
      title: 'Senior Full-Stack Engineer',
      email: 'alex.morgan@example.com',
      phone: '+44 20 7946 0958',
      location: 'London, UK',
      website: 'alexmorgan.dev',
      linkedin: 'linkedin.com/in/alexmorgan',
      github: 'github.com/alexmorgan',
    },
    summary:
      'Full-stack engineer with 8+ years of experience shipping fast, accessible web products at scale. I care about clean architecture, developer experience and measurable impact, and I enjoy mentoring engineers and turning ambiguous problems into reliable systems.',
    experience: [
      {
        role: 'Senior Software Engineer',
        company: 'Brightwave',
        location: 'London (hybrid)',
        start: 'Mar 2021',
        end: 'Present',
        description:
          '- Led a team of 5 engineers rebuilding the customer dashboard in React + TypeScript, used by 120k monthly users\n- Cut p95 page load from 3.8s to 1.2s through code-splitting, edge caching and image optimisation\n- Designed an event-driven billing service (Node.js, Kafka) processing 2M+ events/day with 99.98% uptime\n- Introduced a shared design system adopted by 4 product teams, reducing UI bugs by 35%',
        tech: 'TypeScript, React, Next.js, Node.js, Kafka, PostgreSQL, AWS',
      },
      {
        role: 'Software Engineer',
        company: 'Nimbus Labs',
        location: 'Manchester',
        start: 'Jun 2017',
        end: 'Feb 2021',
        description:
          '- Built a real-time analytics UI with WebSockets and D3 for 300+ enterprise customers\n- Migrated CI from Jenkins to GitHub Actions, cutting build times by 60%\n- Raised Lighthouse accessibility score from 62 to 98 and mentored 3 junior developers',
        tech: 'JavaScript, Vue, Python, Django, Redis, Docker',
      },
    ],
    education: [
      {
        degree: 'BSc Computer Science',
        school: 'University of Leeds',
        location: 'Leeds, UK',
        start: '2013',
        end: '2016',
        description: 'First Class Honours · Thesis on distributed caching',
      },
    ],
    projects: [
      {
        name: 'tinychart',
        link: 'github.com/alexmorgan/tinychart',
        description:
          'Zero-dependency 3 kB charting library with 2.4k GitHub stars and 40k weekly npm downloads.',
        tech: 'TypeScript, Canvas, Vitest',
      },
      {
        name: 'envguard',
        link: 'github.com/alexmorgan/envguard',
        description:
          'CLI that validates environment variables against a schema before deploys; used in 600+ repos.',
        tech: 'Go, Cobra, GitHub Actions',
      },
    ],
    certifications: [
      {
        name: 'AWS Certified Solutions Architect – Associate',
        issuer: 'Amazon Web Services',
        date: '2023',
      },
    ],
    languages: [
      { name: 'English', level: 'Native' },
      { name: 'Spanish', level: 'Intermediate' },
    ],
    skills:
      'Languages: TypeScript, JavaScript, Go, Python, SQL\nFrontend: React, Next.js, Vue, Tailwind CSS\nBackend: Node.js, GraphQL, REST, Kafka, PostgreSQL, Redis\nCloud & DevOps: AWS, Docker, Kubernetes, Terraform, GitHub Actions\nPractices: TDD, System design, Accessibility, Code review',
    interests: 'Open source, Climbing, Mechanical keyboards',
    extra: { other: 'Driving licence: category B\nNotice period: 1 month' },
    consent: '',
  }),

  pl: (t) => ({
    personal: {
      fullName: 'Katarzyna Nowak',
      title: 'Senior .NET Developer',
      email: 'katarzyna.nowak@example.com',
      phone: '+48 600 123 456',
      location: 'Kraków, Polska',
      website: 'knowak.dev',
      linkedin: 'linkedin.com/in/katarzynanowak',
      github: 'github.com/knowak',
    },
    summary:
      'Programistka .NET z 7-letnim doświadczeniem w projektowaniu i rozwijaniu skalowalnych aplikacji webowych i API. Specjalizuję się w ASP.NET Core, Entity Framework Core i rozwiązaniach chmurowych Azure. Lubię prowadzić code review, dzielić się wiedzą i wdrażać dobre praktyki w zespole.',
    experience: [
      {
        role: 'Senior .NET Developer',
        company: 'Fintech Solutions Sp. z o.o.',
        location: 'Kraków (hybrydowo)',
        start: '03.2021',
        end: 'obecnie',
        description:
          '- Zaprojektowałam i wdrożyłam mikroserwis płatności (ASP.NET Core, MediatR, CQRS) obsługujący 1,5 mln transakcji miesięcznie\n- Zoptymalizowałam zapytania Entity Framework Core i LINQ, skracając czas odpowiedzi API o 65%\n- Przeprowadziłam migrację z .NET Framework 4.8 do .NET 8 bez przestojów\n- Mentoring 4 programistów i prowadzenie code review w zespole 8 osób',
        tech: 'C#, .NET 8, ASP.NET Core, Entity Framework Core, LINQ, MS SQL Server, Azure, RabbitMQ',
      },
      {
        role: '.NET Developer',
        company: 'SoftHouse S.A.',
        location: 'Katowice',
        start: '07.2018',
        end: '02.2021',
        description:
          '- Rozwijałam system ERP dla ponad 200 firm z branży logistycznej\n- Wdrożyłam testy automatyczne (xUnit, Moq), zwiększając pokrycie kodu z 20% do 75%\n- Zbudowałam pipeline CI/CD w Azure DevOps, skracając czas wdrożenia z 2 godzin do 15 minut',
        tech: 'C#, ASP.NET MVC, Entity Framework, Angular, Azure DevOps',
      },
    ],
    education: [
      {
        degree: 'Informatyka, magister inżynier',
        school: 'AGH Akademia Górniczo-Hutnicza',
        location: 'Kraków',
        start: '2013',
        end: '2018',
        description: 'Praca magisterska: systemy rozproszone w chmurze',
      },
    ],
    projects: [
      {
        name: 'EfCore.Audit',
        link: 'github.com/knowak/efcore-audit',
        description:
          'Biblioteka NuGet do automatycznego audytu zmian w Entity Framework Core — 900+ gwiazdek i 120 tys. pobrań.',
        tech: 'C#, .NET, Entity Framework Core, xUnit',
      },
      {
        name: 'fastapi-starter',
        link: 'github.com/knowak/fastapi-starter',
        description:
          'Szablon projektu FastAPI z uwierzytelnianiem JWT, Alembic i Dockerem, używany na warsztatach dla studentów.',
        tech: 'Python, FastAPI, SQLAlchemy, Docker',
      },
    ],
    certifications: [
      {
        name: 'Microsoft Certified: Azure Developer Associate (AZ-204)',
        issuer: 'Microsoft',
        date: '2023',
      },
    ],
    languages: [
      { name: 'Polski', level: 'Native' },
      { name: 'Angielski', level: 'Advanced' },
      { name: 'Niemiecki', level: 'Basic' },
    ],
    skills:
      'Języki programowania: C#, SQL, TypeScript, Python\nBackend: ASP.NET Core, Entity Framework Core, LINQ, MediatR, SignalR\nFrontend: Angular, React\nBazy danych: MS SQL Server, PostgreSQL, Redis\nChmura i DevOps: Azure, Docker, Azure DevOps, GitHub Actions\nTesty: xUnit, Moq, Testcontainers',
    interests: 'Open source, Wspinaczka, Gry planszowe',
    extra: { other: 'Prawo jazdy kat. B\nOkres wypowiedzenia: 1 miesiąc' },
    consent: t('consent.text'),
  }),
};

/** Replaces the form with the sample in the current language, keeping settings and the photo (CVMaker "Load example"). */
export function loadSample(state: CvState, t: Translate): CvState {
  const sample = SAMPLES[state.settings.lang](t);
  const next = mergeState(emptyState(state.settings.lang), {
    ...sample,
    settings: { ...state.settings },
  });
  next.personal.photo = state.personal.photo;
  return next;
}

/** Fully filled sample (photo placeholder, additional info) shown next to the user's CV. */
export function exampleData(settings: Settings, t: Translate): CvState {
  const sample = SAMPLES[settings.lang](t);
  const data = mergeState(emptyState(settings.lang), { ...sample, settings });
  data.personal.photo = avatar(data.personal.fullName, settings.accent);
  data.extra.disability = true;
  data.extra.disabilityDegree = 'light';
  return data;
}
