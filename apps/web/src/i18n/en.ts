/** Strings of the app shell. Editor and CV strings come from the CVMaker dictionary in @jmac/cv-engine. */
export const en = {
  'landing.title': 'JustMakeAwsomeCv',
  'landing.tagline': 'Build a CV that fits the job — and keep every application under control.',
  'landing.status':
    'Early development. Guest mode works fully in your browser; accounts are coming soon.',
  'landing.features.cv': 'CV editor with 41 templates and a live A4 preview',
  'landing.features.offers': 'Job offers, recruitment stages and duplicate detection',
  'landing.features.ai': 'AI that tailors your CV using only facts from your profile',
  'landing.cta': 'Create your CV',
  'landing.language': 'Language',
  'editor.home': 'Home',
  'editor.saveFailed': 'Could not save in this browser (storage full or blocked).',
} as const;

/** Shape every translation must follow (same keys as English, any string values). */
export type Translation = Record<keyof typeof en, string>;
