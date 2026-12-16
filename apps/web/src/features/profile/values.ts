import type { TFunction } from 'i18next';
import type {
  Certification,
  CertificationRequest,
  Education,
  EducationRequest,
  EntryKind,
  EntryTypes,
  Experience,
  ExperienceRequest,
  Language,
  LanguageRequest,
  Project,
  ProjectElementKind,
  ProjectRequest,
} from './api';

/** A bullet of an experience or an element of a project: bilingual text with the ID it keeps. */
export interface ItemValues {
  /** Stable React key, also for rows not saved yet. */
  key: string;
  /** The API ID of a saved row (CV tailoring refers to it), or null for a new row. */
  id: string | null;
  textPl: string;
  textEn: string;
  kind: ProjectElementKind;
}

/** Form values of any entry: text fields, checkboxes and (experiences, projects) child rows. */
export interface EntryValues {
  fields: Record<string, string>;
  flags: Record<string, boolean>;
  items: ItemValues[];
}

/** The kinds of entries (an alias, so the screens need not import the API types). */
export type EntryKindName = EntryKind;

export interface FieldSpec {
  name: string;
  /** Translation key of the label. */
  label: string;
  type?: 'text' | 'textarea' | 'url' | 'date' | 'checkbox' | 'level';
  max?: number;
  required?: boolean;
  /** Spans both columns of the form. */
  wide?: boolean;
  /** Rarely needed: folded under More details. */
  more?: boolean;
}

/** What the form needs from a spec: its fields and child rows (the same for every kind). */
export type FormSpec = Pick<EntrySpec<EntryKind>, 'fields' | 'items'>;

export interface EntrySpec<K extends EntryKind> {
  kind: K;
  fields: FieldSpec[];
  /** Child rows: experience bullets or project elements. */
  items?: { label: string; max: number; withKind: boolean };
  toValues: (entry?: EntryTypes[K]['entry']) => EntryValues;
  toRequest: (
    values: EntryValues,
    sortOrder: number,
    entry?: EntryTypes[K]['entry'],
  ) => EntryTypes[K]['request'];
  /** As the list shows the entry: a title and one line of details. */
  heading: (entry: EntryTypes[K]['entry']) => string;
  details: (entry: EntryTypes[K]['entry']) => string;
}

/** Item text limit of the API (bullets and project elements). */
export const ITEM_MAX = 1000;

let nextKey = 0;
export const newKey = () => `new-${String(++nextKey)}`;

export const emptyItem = (): ItemValues => ({
  key: newKey(),
  id: null,
  textPl: '',
  textEn: '',
  kind: 'Feature',
});

const text = (value: string | undefined) => (value?.trim() ? value.trim() : null);
const show = (value: string | null | undefined) => value ?? '';
const join = (...parts: (string | null | undefined)[]) =>
  parts.filter((part) => part?.trim()).join(' · ');
const period = (start: string | null, end: string | null) =>
  start || end ? `${show(start)}–${show(end)}` : '';

const items = (rows: { id: string; textPl: string | null; textEn: string | null }[]) =>
  rows.map((row) => ({
    key: row.id,
    id: row.id,
    textPl: show(row.textPl),
    textEn: show(row.textEn),
    kind: 'kind' in row ? (row.kind as ProjectElementKind) : 'Feature',
  }));

/** Rows with text in at least one language; empty rows are dropped instead of being refused. */
const filled = (rows: ItemValues[]) =>
  rows.filter((row) => row.textPl.trim() !== '' || row.textEn.trim() !== '');

const values = (
  fields: Record<string, string | null | undefined>,
  flags: Record<string, boolean> = {},
  rows: ItemValues[] = [],
): EntryValues => ({
  fields: Object.fromEntries(Object.entries(fields).map(([key, value]) => [key, show(value)])),
  flags,
  items: rows,
});

export const experienceSpec: EntrySpec<'experiences'> = {
  kind: 'experiences',
  fields: [
    { name: 'role', label: 'profile.field.role', max: 200, required: true },
    { name: 'company', label: 'profile.field.company', max: 300, required: true },
    { name: 'location', label: 'profile.field.location', max: 400, more: true },
    { name: 'start', label: 'profile.field.start', max: 40 },
    { name: 'end', label: 'profile.field.end', max: 40 },
    { name: 'tech', label: 'profile.field.tech', max: 1000, wide: true, more: true },
    {
      name: 'summary',
      label: 'profile.field.summary',
      type: 'textarea',
      max: 2000,
      wide: true,
      more: true,
    },
  ],
  items: { label: 'profile.bullets', max: 30, withKind: false },
  toValues: (e?: Experience) =>
    values(
      {
        role: e?.role,
        company: e?.company,
        location: e?.location,
        start: e?.start,
        end: e?.end,
        tech: e?.tech,
        summary: e?.summary,
      },
      {},
      items(e?.bullets ?? []),
    ),
  toRequest: (v, sortOrder, e): ExperienceRequest => ({
    role: v.fields.role?.trim() ?? '',
    company: v.fields.company?.trim() ?? '',
    location: text(v.fields.location),
    start: text(v.fields.start),
    end: text(v.fields.end),
    // Dates are not edited here (the free-text period is what the CV shows); keep the stored ones.
    startDate: e?.startDate ?? null,
    endDate: e?.endDate ?? null,
    summary: text(v.fields.summary),
    tech: text(v.fields.tech),
    sortOrder,
    bullets: filled(v.items).map((row) => ({
      id: row.id,
      textPl: text(row.textPl),
      textEn: text(row.textEn),
    })),
  }),
  heading: (e) => `${e.role} — ${e.company}`,
  details: (e) => join(period(e.start, e.end), e.location, e.tech),
};

export const projectSpec: EntrySpec<'projects'> = {
  kind: 'projects',
  fields: [
    { name: 'name', label: 'profile.field.projectName', max: 200, required: true },
    { name: 'link', label: 'profile.field.link', type: 'url', max: 500, more: true },
    { name: 'tech', label: 'profile.field.tech', max: 1000, wide: true },
    {
      name: 'descriptionPl',
      label: 'profile.field.descriptionPl',
      type: 'textarea',
      max: 2000,
    },
    {
      name: 'descriptionEn',
      label: 'profile.field.descriptionEn',
      type: 'textarea',
      max: 2000,
    },
    {
      name: 'isPublic',
      label: 'profile.field.isPublic',
      type: 'checkbox',
      wide: true,
      more: true,
    },
  ],
  items: { label: 'profile.elements', max: 40, withKind: true },
  toValues: (p?: Project) =>
    values(
      {
        name: p?.name,
        link: p?.link,
        tech: p?.tech,
        descriptionPl: p?.descriptionPl,
        descriptionEn: p?.descriptionEn,
      },
      { isPublic: p?.isPublic ?? false },
      items(p?.elements ?? []),
    ),
  toRequest: (v, sortOrder): ProjectRequest => ({
    name: v.fields.name?.trim() ?? '',
    link: text(v.fields.link),
    descriptionPl: text(v.fields.descriptionPl),
    descriptionEn: text(v.fields.descriptionEn),
    tech: text(v.fields.tech),
    isPublic: v.flags.isPublic ?? false,
    sortOrder,
    elements: filled(v.items).map((row) => ({
      id: row.id,
      textPl: text(row.textPl),
      textEn: text(row.textEn),
      kind: row.kind,
    })),
  }),
  heading: (p) => p.name,
  details: (p) => join(p.tech, p.link),
};

export const certificationSpec: EntrySpec<'certifications'> = {
  kind: 'certifications',
  fields: [
    { name: 'name', label: 'profile.field.certName', max: 300, required: true },
    { name: 'issuer', label: 'profile.field.issuer', max: 200 },
    { name: 'date', label: 'profile.field.date', max: 40 },
    { name: 'expiresAt', label: 'profile.field.expiresAt', type: 'date', more: true },
    {
      name: 'credentialUrl',
      label: 'profile.field.credentialUrl',
      type: 'url',
      max: 500,
      wide: true,
      more: true,
    },
  ],
  toValues: (c?: Certification) =>
    values({
      name: c?.name,
      issuer: c?.issuer,
      date: c?.date,
      expiresAt: c?.expiresAt,
      credentialUrl: c?.credentialUrl,
    }),
  toRequest: (v, sortOrder): CertificationRequest => ({
    name: v.fields.name?.trim() ?? '',
    issuer: text(v.fields.issuer),
    date: text(v.fields.date),
    credentialUrl: text(v.fields.credentialUrl),
    expiresAt: text(v.fields.expiresAt),
    sortOrder,
  }),
  heading: (c) => c.name,
  details: (c) => join(c.issuer, c.date),
};

export const educationSpec: EntrySpec<'educations'> = {
  kind: 'educations',
  fields: [
    { name: 'degree', label: 'profile.field.degree', max: 300, required: true },
    { name: 'school', label: 'profile.field.school', max: 300 },
    { name: 'start', label: 'profile.field.start', max: 40 },
    { name: 'end', label: 'profile.field.end', max: 40 },
    { name: 'location', label: 'profile.field.location', max: 400, wide: true, more: true },
    {
      name: 'description',
      label: 'profile.field.description',
      type: 'textarea',
      max: 2000,
      wide: true,
      more: true,
    },
  ],
  toValues: (e?: Education) =>
    values({
      degree: e?.degree,
      school: e?.school,
      start: e?.start,
      end: e?.end,
      location: e?.location,
      description: e?.description,
    }),
  toRequest: (v, sortOrder): EducationRequest => ({
    degree: v.fields.degree?.trim() ?? '',
    school: text(v.fields.school),
    start: text(v.fields.start),
    end: text(v.fields.end),
    location: text(v.fields.location),
    description: text(v.fields.description),
    sortOrder,
  }),
  heading: (e) => e.degree,
  details: (e) => join(e.school, period(e.start, e.end)),
};

/** CVMaker language levels (labels come from its `level.*` keys). */
export const LANGUAGE_LEVELS = ['Native', 'Fluent', 'Advanced', 'Intermediate', 'Basic'] as const;

export const languageSpec: EntrySpec<'languages'> = {
  kind: 'languages',
  fields: [
    { name: 'name', label: 'profile.field.languageName', max: 100, required: true },
    { name: 'level', label: 'profile.field.level', type: 'level', max: 40 },
  ],
  toValues: (l?: Language) => values({ name: l?.name, level: l?.level }),
  toRequest: (v, sortOrder): LanguageRequest => ({
    name: v.fields.name?.trim() ?? '',
    level: text(v.fields.level),
    sortOrder,
  }),
  heading: (l) => l.name,
  details: () => '',
};

/** Errors by field name, by `items.<index>.pl|en` for child rows, or `items` for the row count. */
export type EntryErrors = Record<string, string>;

type Translate = TFunction;

/** The rules of the API validators, checked before sending. */
export function validateEntry(spec: FormSpec, value: EntryValues, t: Translate): EntryErrors {
  const errors: EntryErrors = {};
  for (const field of spec.fields) {
    const current = value.fields[field.name] ?? '';
    if (field.required && !current.trim()) {
      errors[field.name] = t('profile.error.required');
    } else if (field.max !== undefined && current.trim().length > field.max) {
      errors[field.name] = t('profile.error.tooLong', { max: field.max });
    }
  }

  if (spec.items) {
    const rows = filled(value.items);
    if (rows.length > spec.items.max) {
      errors.items = t('profile.error.tooMany', { max: spec.items.max });
    }

    value.items.forEach((row, index) => {
      // Per language, so the error and the focus land on the field that is too long.
      if (row.textPl.trim().length > ITEM_MAX) {
        errors[`items.${String(index)}.pl`] = t('profile.error.tooLong', { max: ITEM_MAX });
      }

      if (row.textEn.trim().length > ITEM_MAX) {
        errors[`items.${String(index)}.en`] = t('profile.error.tooLong', { max: ITEM_MAX });
      }
    });
  }

  return errors;
}
