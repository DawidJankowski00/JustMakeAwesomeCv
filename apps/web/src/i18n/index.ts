import { dict } from '@jmac/cv-engine';
import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import { en } from './en';
import { pl } from './pl';

export const supportedLanguages = ['en', 'pl'] as const;
export type SupportedLanguage = (typeof supportedLanguages)[number];

export function isSupportedLanguage(value: string): value is SupportedLanguage {
  return (supportedLanguages as readonly string[]).includes(value);
}

const preferred = typeof navigator === 'undefined' ? 'en' : navigator.language.slice(0, 2);

// Keys are flat ("btn.save") and placeholders use single braces ("{name}") as in CVMaker.
void i18n.use(initReactI18next).init({
  resources: {
    en: { translation: { ...dict.en, ...en } },
    pl: { translation: { ...dict.pl, ...pl } },
  },
  lng: isSupportedLanguage(preferred) ? preferred : 'en',
  fallbackLng: 'en',
  keySeparator: false,
  nsSeparator: false,
  interpolation: { escapeValue: false, prefix: '{', suffix: '}' },
  returnNull: false,
});

export default i18n;
