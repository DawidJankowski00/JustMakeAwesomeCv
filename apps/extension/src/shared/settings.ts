import { config, DEFAULT_LOCAL_PORT, localOrigin } from './config';
import { browserLanguage, type Language } from './i18n';
import { read, watch, write } from './store';

export interface Settings {
  language: Language;
  /** Stage given to offers saved from the extension. */
  defaultStage: 'Saved' | 'Applied';
  /** CV language preselected in the form; null: not chosen. */
  cvLanguage: 'pl' | 'en' | null;
  /** TCP port of the local edition API on 127.0.0.1 (used in `local` build mode). */
  localPort: number;
}

const KEY = 'settings';

export const isValidPort = (port: number): boolean =>
  Number.isInteger(port) && port >= 1 && port <= 65_535;

export const defaultSettings = (): Settings => ({
  language: browserLanguage(),
  defaultStage: 'Saved',
  cvLanguage: null,
  localPort: DEFAULT_LOCAL_PORT,
});

const withDefaults = (stored: Partial<Settings> | undefined): Settings => {
  const base = defaultSettings();
  const port = stored?.localPort;
  return {
    ...base,
    ...stored,
    localPort: typeof port === 'number' && isValidPort(port) ? port : base.localPort,
  };
};

export async function getSettings(): Promise<Settings> {
  return withDefaults(await read<Partial<Settings>>('local', KEY));
}

export async function saveSettings(patch: Partial<Settings>): Promise<Settings> {
  const next = withDefaults({ ...(await getSettings()), ...patch });
  await write('local', KEY, next);
  return next;
}

/** Resolves the API origin for the current build mode (dynamic port on 127.0.0.1 in `local` mode). */
export async function resolveApiUrl(): Promise<string> {
  if (config.auth !== 'local') {
    return config.apiUrl;
  }

  const { localPort } = await getSettings();
  return localOrigin(localPort);
}

export const watchSettings = (listener: (settings: Settings) => void) =>
  watch('local', KEY, (value) => {
    listener(withDefaults(value as Partial<Settings> | undefined));
  });
