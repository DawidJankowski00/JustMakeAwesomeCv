import { browserLanguage, type Language } from './i18n';
import { read, watch, write } from './store';

export interface Settings {
  language: Language;
  /** Stage given to offers saved from the extension. */
  defaultStage: 'Saved' | 'Applied';
  /** CV language preselected in the form; null: not chosen. */
  cvLanguage: 'pl' | 'en' | null;
}

const KEY = 'settings';

export const defaultSettings = (): Settings => ({
  language: browserLanguage(),
  defaultStage: 'Saved',
  cvLanguage: null,
});

const withDefaults = (stored: Partial<Settings> | undefined): Settings => ({
  ...defaultSettings(),
  ...stored,
});

export async function getSettings(): Promise<Settings> {
  return withDefaults(await read<Partial<Settings>>('local', KEY));
}

export async function saveSettings(patch: Partial<Settings>): Promise<Settings> {
  const next = { ...(await getSettings()), ...patch };
  await write('local', KEY, next);
  return next;
}

export const watchSettings = (listener: (settings: Settings) => void) =>
  watch('local', KEY, (value) => {
    listener(withDefaults(value as Partial<Settings> | undefined));
  });
