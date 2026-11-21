/** The CV sections a tailored CV changes; the user keeps the tailored or the base version of each. */
export const TAILORED_SECTIONS = [
  'title',
  'summary',
  'skills',
  'experience',
  'projects',
  'certifications',
] as const;

export type SectionKey = (typeof TAILORED_SECTIONS)[number];

type Json = Record<string, unknown>;

export interface LineDiff {
  text: string;
  status: 'same' | 'added' | 'removed';
}

/** A position, project or certificate: in both CVs, only in the tailored one, or only in the base one. */
export interface EntryDiff {
  key: string;
  label: string;
  status: 'kept' | 'added' | 'removed';
  lines: LineDiff[];
}

export interface SectionDiff {
  key: SectionKey;
  changed: boolean;
  /** Title and summary: the text before and after. */
  before?: string;
  after?: string;
  /** Skills: one line per group. */
  lines?: LineDiff[];
  /** Experience, projects, certificates. */
  entries?: EntryDiff[];
}

const isObject = (value: unknown): value is Json =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const text = (value: unknown) => (typeof value === 'string' ? value.trim() : '');

const items = (cv: Json | null, key: string): Json[] =>
  Array.isArray(cv?.[key]) ? (cv[key] as unknown[]).filter(isObject) : [];

const lines = (value: unknown) =>
  text(value)
    .split('\n')
    .map((line) => line.trim())
    .filter(Boolean);

/** Lines of the tailored version in its order, then the lines only the base version had. */
function diffLines(before: string[], after: string[]): LineDiff[] {
  const kept = new Set(before);
  const now = new Set(after);
  return [
    ...after.map((line) => ({ text: line, status: kept.has(line) ? 'same' : 'added' }) as const),
    ...before
      .filter((line) => !now.has(line))
      .map((line) => ({ text: line, status: 'removed' }) as const),
  ];
}

interface Described {
  key: string;
  label: string;
  lines: string[];
}

function diffEntries(before: Described[], after: Described[]): EntryDiff[] {
  const byKey = new Map(before.map((entry) => [entry.key, entry]));
  const afterKeys = new Set(after.map((entry) => entry.key));
  return [
    ...after.map((entry) => {
      const previous = byKey.get(entry.key);
      return {
        key: entry.key,
        label: entry.label,
        status: previous ? 'kept' : 'added',
        lines: diffLines(previous?.lines ?? [], entry.lines),
      } as const;
    }),
    ...before
      .filter((entry) => !afterKeys.has(entry.key))
      .map(
        (entry) =>
          ({
            key: entry.key,
            label: entry.label,
            status: 'removed',
            lines: entry.lines.map((line) => ({ text: line, status: 'removed' }) as const),
          }) as const,
      ),
  ];
}

const positions = (cv: Json | null): Described[] =>
  items(cv, 'experience').map((item) => ({
    key: `${text(item.role)}|${text(item.company)}`,
    label: [text(item.role), text(item.company)].filter(Boolean).join(' — '),
    lines: lines(item.description),
  }));

const projects = (cv: Json | null): Described[] =>
  items(cv, 'projects').map((item) => ({
    key: text(item.name),
    label: text(item.name),
    lines: lines(item.description),
  }));

const certificates = (cv: Json | null): Described[] =>
  items(cv, 'certifications').map((item) => ({
    key: text(item.name),
    label: [text(item.name), text(item.issuer)].filter(Boolean).join(' — '),
    lines: [],
  }));

const headline = (cv: Json | null) => text(isObject(cv?.personal) ? cv.personal.title : undefined);

const changedLines = (diff: LineDiff[]) => diff.some((line) => line.status !== 'same');

const changedEntries = (diff: EntryDiff[]) =>
  diff.some((entry) => entry.status !== 'kept' || changedLines(entry.lines));

/**
 * What the tailoring changes in each section, compared with the base CV (without a base CV everything
 * is new). Entries are matched by position and company, project name or certificate name.
 */
export function diffCv(base: Json | null, tailored: Json): SectionDiff[] {
  const title = { before: headline(base), after: headline(tailored) };
  const summary = { before: text(base?.summary), after: text(tailored.summary) };
  const skills = diffLines(lines(base?.skills), lines(tailored.skills));
  const experience = diffEntries(positions(base), positions(tailored));
  const projectDiff = diffEntries(projects(base), projects(tailored));
  const certificateDiff = diffEntries(certificates(base), certificates(tailored));

  return [
    { key: 'title', changed: title.before !== title.after, ...title },
    { key: 'summary', changed: summary.before !== summary.after, ...summary },
    { key: 'skills', changed: changedLines(skills), lines: skills },
    { key: 'experience', changed: changedEntries(experience), entries: experience },
    { key: 'projects', changed: changedEntries(projectDiff), entries: projectDiff },
    { key: 'certifications', changed: changedEntries(certificateDiff), entries: certificateDiff },
  ];
}

/**
 * The CV to save: the tailored one, with the sections the user chose to keep from the base CV copied
 * back unchanged (the headline is <c>personal.title</c>; the rest of the personal data is always the
 * base CV's).
 */
export function mergeCv(
  base: Json | null,
  tailored: Json,
  keepBase: ReadonlySet<SectionKey>,
): Json {
  const result = structuredClone(tailored);
  if (!base) {
    return result;
  }

  for (const key of keepBase) {
    if (key === 'title') {
      const personal = isObject(result.personal) ? result.personal : {};
      const baseTitle = isObject(base.personal) ? base.personal.title : undefined;
      if (baseTitle === undefined) {
        delete personal.title;
      } else {
        personal.title = baseTitle;
      }

      result.personal = personal;
    } else if (key in base) {
      result[key] = structuredClone(base[key]);
    } else {
      Reflect.deleteProperty(result, key);
    }
  }

  return result;
}
