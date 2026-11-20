import type { TFunction } from 'i18next';
import type { CatalogSkill, UserSkill, UserSkillRequest } from './api';

/** A skill row of the form: numbers are kept as typed and parsed on save. */
export interface SkillRow {
  key: string;
  /** Catalogue ID, or null for a name the catalogue does not know yet (the API adds it). */
  skillId: string | null;
  name: string;
  category: string;
  isApproved: boolean;
  level: string;
  years: string;
  lastUsedYear: string;
  isHighlighted: boolean;
  note: string;
}

const show = (value: number | null | undefined) =>
  value === null || value === undefined ? '' : String(value);

export function skillToRow(
  skill: Pick<UserSkill, 'skill' | 'isHighlighted'> & Partial<UserSkill>,
): SkillRow {
  const catalog: CatalogSkill = skill.skill;
  return {
    key: skill.id ?? catalog.id,
    skillId: catalog.id,
    name: catalog.name,
    category: catalog.category,
    isApproved: catalog.isApproved,
    level: show(skill.level),
    years: show(skill.yearsOfExperience),
    lastUsedYear: show(skill.lastUsedYear),
    isHighlighted: skill.isHighlighted,
    note: skill.note ?? '',
  };
}

const number = (value: string) => {
  const trimmed = value.replace(',', '.').trim();
  return trimmed === '' ? null : Number(trimmed);
};

export function rowsToRequest(rows: SkillRow[]): UserSkillRequest[] {
  return rows.map((row) => ({
    skillId: row.skillId,
    name: row.skillId ? null : row.name,
    category: row.skillId ? null : row.category,
    level: number(row.level),
    yearsOfExperience: number(row.years),
    lastUsedYear: number(row.lastUsedYear),
    isHighlighted: row.isHighlighted,
    note: row.note.trim() ? row.note.trim() : null,
  }));
}

type Translate = TFunction;

/** The rules of the API validator, keyed by `<row key>.<field>`. */
export function validateSkills(rows: SkillRow[], t: Translate): Record<string, string> {
  const errors: Record<string, string> = {};
  const outside = (value: number | null, min: number, max: number, integer: boolean) =>
    value !== null &&
    (!Number.isFinite(value) ||
      value < min ||
      value > max ||
      (integer && !Number.isInteger(value)));

  for (const row of rows) {
    const years = number(row.years);
    if (outside(years, 0, 60, false)) {
      errors[`${row.key}.years`] = t('profile.error.between', { min: 0, max: 60 });
    } else if (years !== null && Math.abs(years * 10 - Math.round(years * 10)) > 1e-9) {
      // Stored with one decimal place: 2.25 would be rounded silently.
      errors[`${row.key}.years`] = t('profile.error.oneDecimal');
    }

    if (outside(number(row.lastUsedYear), 1970, 2100, true)) {
      errors[`${row.key}.lastUsedYear`] = t('profile.error.year');
    }

    if (row.note.trim().length > 300) {
      errors[`${row.key}.note`] = t('profile.error.tooLong', { max: 300 });
    }
  }

  if (rows.length > 300) {
    errors.count = t('profile.error.tooMany', { max: 300 });
  }

  return errors;
}
