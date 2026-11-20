/** Sections of the profile page, in the order of its tabs (`/profile?section=…`). */
export const PROFILE_SECTIONS = [
  'skills',
  'experiences',
  'projects',
  'certifications',
  'educations',
  'languages',
  'import',
] as const;

export type ProfileSection = (typeof PROFILE_SECTIONS)[number];

export const isProfileSection = (value: unknown): value is ProfileSection =>
  typeof value === 'string' && (PROFILE_SECTIONS as readonly string[]).includes(value);
