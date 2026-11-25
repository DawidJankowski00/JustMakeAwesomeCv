import { SKILL_CATEGORIES, type Certification, type Profile, type UserSkill } from './api';
import {
  certificationSpec,
  educationSpec,
  experienceSpec,
  languageSpec,
  projectSpec,
  type EntryKindName,
} from './values';

/** Lower case without diacritics, so "lodz" finds "Łódź". */
export const fold = (text: string) =>
  text.toLowerCase().replaceAll('ł', 'l').normalize('NFD').replace(/\p{M}/gu, '');

/** Every word of the filter is in one of the texts. */
export function matches(filter: string, texts: (string | null | undefined)[]): boolean {
  const words = fold(filter).split(/\s+/).filter(Boolean);
  const all = fold(texts.filter(Boolean).join('\n'));
  return words.every((word) => all.includes(word));
}

export type Expiry = 'none' | 'valid' | 'expired';

/** Whether a certificate is past its last day. Dates are compared as the API's yyyy-mm-dd texts. */
export const expiryOf = (certificate: Pick<Certification, 'expiresAt'>, today: string): Expiry =>
  !certificate.expiresAt ? 'none' : certificate.expiresAt < today ? 'expired' : 'valid';

/** Today as yyyy-mm-dd on this computer's calendar. */
export function localDay(now: Date): string {
  const part = (value: number) => String(value).padStart(2, '0');
  return `${String(now.getFullYear())}-${part(now.getMonth() + 1)}-${part(now.getDate())}`;
}

export interface SkillGroup {
  category: string;
  skills: UserSkill[];
}

/** Skills by category in the CV's order (a category outside it last); the best known first. */
export function groupSkills(skills: readonly UserSkill[]): SkillGroup[] {
  const order = (category: string) => {
    const index = (SKILL_CATEGORIES as readonly string[]).indexOf(category);
    return index < 0 ? SKILL_CATEGORIES.length : index;
  };
  const groups = new Map<string, UserSkill[]>();
  for (const skill of skills) {
    groups.set(skill.skill.category, [...(groups.get(skill.skill.category) ?? []), skill]);
  }

  return [...groups]
    .map(([category, list]) => ({
      category,
      skills: [...list].sort(
        (a, b) =>
          Number(b.isHighlighted) - Number(a.isHighlighted) ||
          (b.level ?? 0) - (a.level ?? 0) ||
          a.skill.name.localeCompare(b.skill.name),
      ),
    }))
    .sort((a, b) => order(a.category) - order(b.category) || a.category.localeCompare(b.category));
}

/** An entry as a card of the overview lists it. */
export interface OverviewEntry {
  id: string;
  heading: string;
  details: string;
  /** Texts of its bullets or elements. */
  rows: string[];
  expiresAt: string | null;
}

const rowTexts = (rows: { textPl: string | null; textEn: string | null }[]) =>
  rows.flatMap((row) => [row.textPl, row.textEn]).filter((text): text is string => !!text);

/** The entries of every card, in their order. */
export function overviewEntries(
  profile: Profile,
  levelName: (level: string) => string,
): Record<EntryKindName, OverviewEntry[]> {
  return {
    certifications: profile.certifications.map((c) => ({
      id: c.id,
      heading: certificationSpec.heading(c),
      details: certificationSpec.details(c),
      rows: [],
      expiresAt: c.expiresAt,
    })),
    educations: profile.educations.map((e) => ({
      id: e.id,
      heading: educationSpec.heading(e),
      details: educationSpec.details(e),
      rows: e.description ? [e.description] : [],
      expiresAt: null,
    })),
    languages: profile.languages.map((l) => ({
      id: l.id,
      heading: languageSpec.heading(l),
      details: l.level ? levelName(l.level) : '',
      rows: [],
      expiresAt: null,
    })),
    projects: profile.projects.map((p) => ({
      id: p.id,
      heading: projectSpec.heading(p),
      details: projectSpec.details(p),
      rows: [p.descriptionPl, p.descriptionEn]
        .filter((text): text is string => !!text)
        .concat(rowTexts(p.elements)),
      expiresAt: null,
    })),
    experiences: profile.experiences.map((e) => ({
      id: e.id,
      heading: experienceSpec.heading(e),
      details: experienceSpec.details(e),
      rows: (e.summary ? [e.summary] : []).concat(rowTexts(e.bullets)),
      expiresAt: null,
    })),
  };
}
