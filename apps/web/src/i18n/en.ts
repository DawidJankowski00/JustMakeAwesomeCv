export const en = {
  app: {
    title: 'JustMakeAwsomeCv',
    tagline: 'Build a CV that fits the job — and keep every application under control.',
    status: 'Early development. The CV editor is coming soon.',
    features: {
      cv: 'CV editor with 41 templates and a live A4 preview',
      offers: 'Job offers, recruitment stages and duplicate detection',
      ai: 'AI that tailors your CV using only facts from your profile',
    },
    language: 'Language',
  },
} as const;

type DeepString<T> = { [K in keyof T]: T[K] extends string ? string : DeepString<T[K]> };

/** Shape every translation must follow (same keys as English, any string values). */
export type Translation = DeepString<typeof en>;
