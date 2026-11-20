import { useEffect, useMemo, useState } from 'react';
import { translator, type Language, type Translate } from '../shared/i18n';
import { defaultSettings, getSettings, watchSettings, type Settings } from '../shared/settings';

/** The settings (null until read), updated when they change in any page of the extension. */
export function useSettings(): Settings | null {
  const [settings, setSettings] = useState<Settings | null>(null);
  useEffect(() => {
    let active = true;
    void getSettings().then((value) => {
      if (active) {
        setSettings(value);
      }
    });
    const unwatch = watchSettings(setSettings);
    return () => {
      active = false;
      unwatch();
    };
  }, []);
  return settings;
}

export function useTranslation(): {
  t: Translate;
  language: Language;
  settings: Settings;
  loaded: boolean;
} {
  const stored = useSettings();
  const settings = useMemo(() => stored ?? defaultSettings(), [stored]);
  const t = useMemo(() => translator(settings.language), [settings.language]);
  return { t, language: settings.language, settings, loaded: stored !== null };
}

/** Keeps the document language in step with the chosen one (screen readers, hyphenation). */
export function useDocumentLanguage(language: Language): void {
  useEffect(() => {
    document.documentElement.lang = language;
  }, [language]);
}
