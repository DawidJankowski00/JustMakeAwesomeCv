import { dict } from './legacy/i18n-dict.js';
import type { Language, Translate } from './model';

export { dict };

export const languages: readonly Language[] = ['en', 'pl'];

/** CVMaker translation rules: the language, then English (unless a fallback is given), then the fallback, then the key. */
export function createTranslator(lang: Language): {
  t: Translate;
  tf: (key: string, vars: Record<string, string | number>) => string;
} {
  const current = dict[lang];
  const t: Translate = (key, fallback) => {
    const value =
      current[key] ?? (lang === 'en' || fallback === undefined ? dict.en[key] : undefined);
    return value ?? fallback ?? key;
  };
  const tf = (key: string, vars: Record<string, string | number>) =>
    t(key).replace(/\{(\w+)\}/g, (_, name: string) => String(vars[name] ?? ''));
  return { t, tf };
}

/** "page"/"pages", with Polish plural forms (strona / strony / stron). */
export function pageWord(count: number, t: Translate): string {
  if (count === 1) {
    return t('page.one');
  }

  const few = count % 10 >= 2 && count % 10 <= 4 && (count % 100 < 10 || count % 100 >= 20);
  return few ? t('page.many') : t('page.many5', t('page.many'));
}
