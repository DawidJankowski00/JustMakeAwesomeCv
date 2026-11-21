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
  /** Unique within the section, also when two entries share a key. */
  id: string;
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
  /** Entries in both CVs come in a different order. */
  reordered?: boolean;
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

/**
 * A line-by-line comparison along the longest common subsequence, like a text diff: a line that moved
 * shows as removed in its old place and added in its new one, and repeated lines are counted.
 */
function diffLines(before: string[], after: string[]): LineDiff[] {
  // common[i][j]: the length of the longest common subsequence of before[i..] and after[j..].
  const common = Array.from({ length: before.length + 1 }, () =>
    new Array<number>(after.length + 1).fill(0),
  );
  const at = (i: number, j: number) => common[i]?.[j] ?? 0;
  for (let i = before.length - 1; i >= 0; i--) {
    for (let j = after.length - 1; j >= 0; j--) {
      const row = common[i];
      if (row) {
        row[j] =
          before[i] === after[j] ? at(i + 1, j + 1) + 1 : Math.max(at(i + 1, j), at(i, j + 1));
      }
    }
  }

  const result: LineDiff[] = [];
  let i = 0;
  let j = 0;
  while (i < before.length || j < after.length) {
    const old = before[i];
    const now = after[j];
    if (old !== undefined && old === now) {
      result.push({ text: old, status: 'same' });
      i++;
      j++;
    } else if (old !== undefined && (now === undefined || at(i + 1, j) >= at(i, j + 1))) {
      result.push({ text: old, status: 'removed' });
      i++;
    } else if (now !== undefined) {
      result.push({ text: now, status: 'added' });
      j++;
    }
  }

  return result;
}

interface Described {
  key: string;
  label: string;
  lines: string[];
}

/**
 * Entries of the tailored version in its order, then the entries only the base version had. Entries
 * with the same key are matched one to one in their order, so a repeated key is never shown twice as
 * kept.
 */
function diffEntries(
  before: Described[],
  after: Described[],
): { entries: EntryDiff[]; reordered: boolean } {
  const unmatched = new Map<string, number[]>();
  before.forEach((entry, index) => {
    unmatched.set(entry.key, [...(unmatched.get(entry.key) ?? []), index]);
  });

  const matched: number[] = [];
  const entries: EntryDiff[] = after.map((entry, index) => {
    const previousIndex = unmatched.get(entry.key)?.shift();
    const previous = previousIndex === undefined ? undefined : before[previousIndex];
    if (previousIndex !== undefined) {
      matched.push(previousIndex);
    }

    return {
      id: `tailored-${String(index)}`,
      key: entry.key,
      label: entry.label,
      status: previous ? 'kept' : 'added',
      lines: diffLines(previous?.lines ?? [], entry.lines),
    };
  });

  const kept = new Set(matched);
  before.forEach((entry, index) => {
    if (!kept.has(index)) {
      entries.push({
        id: `base-${String(index)}`,
        key: entry.key,
        label: entry.label,
        status: 'removed',
        lines: entry.lines.map((line) => ({ text: line, status: 'removed' })),
      });
    }
  });

  const reordered = matched.some(
    (index, position) => position > 0 && index < (matched[position - 1] ?? 0),
  );
  return { entries, reordered };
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

function entrySection(
  key: 'experience' | 'projects' | 'certifications',
  diff: { entries: EntryDiff[]; reordered: boolean },
): SectionDiff {
  const changed =
    diff.reordered ||
    diff.entries.some((entry) => entry.status !== 'kept' || changedLines(entry.lines));
  return { key, changed, entries: diff.entries, reordered: diff.reordered };
}

/**
 * What the tailoring changes in each section, compared with the base CV (without a base CV everything
 * is new). Entries are matched by position and company, project name or certificate name; a different
 * order counts as a change, so the user can keep the base order.
 */
export function diffCv(base: Json | null, tailored: Json): SectionDiff[] {
  const title = { before: headline(base), after: headline(tailored) };
  const summary = { before: text(base?.summary), after: text(tailored.summary) };
  const skills = diffLines(lines(base?.skills), lines(tailored.skills));

  return [
    { key: 'title', changed: title.before !== title.after, ...title },
    { key: 'summary', changed: summary.before !== summary.after, ...summary },
    { key: 'skills', changed: changedLines(skills), lines: skills },
    entrySection('experience', diffEntries(positions(base), positions(tailored))),
    entrySection('projects', diffEntries(projects(base), projects(tailored))),
    entrySection('certifications', diffEntries(certificates(base), certificates(tailored))),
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
