/** The tabs of the My skills page, in their order (`/profile?section=…`), the same as in the desktop app. */
export const PROFILE_TABS = [
  'overview',
  'skills',
  'experiences',
  'projects',
  'certifications',
  'educations',
  'languages',
] as const;

/** Every section with an address: also the proposals (a tab while some wait) and adding from a file or GitHub. */
export const PROFILE_SECTIONS = [...PROFILE_TABS, 'proposals', 'import'] as const;

export type ProfileSection = (typeof PROFILE_SECTIONS)[number];

export const isProfileSection = (value: unknown): value is ProfileSection =>
  typeof value === 'string' && (PROFILE_SECTIONS as readonly string[]).includes(value);
