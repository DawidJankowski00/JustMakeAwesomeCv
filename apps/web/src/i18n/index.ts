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

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, pl: { translation: pl } },
  lng: isSupportedLanguage(preferred) ? preferred : 'en',
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
});

export default i18n;
