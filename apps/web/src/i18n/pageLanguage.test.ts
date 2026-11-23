import { describe, expect, it } from 'vitest';
import i18n from './index';

describe('page language', () => {
  it('follows the interface language on every page', async () => {
    await i18n.changeLanguage('pl');
    expect(document.documentElement.lang).toBe('pl');

    await i18n.changeLanguage('en');
    expect(document.documentElement.lang).toBe('en');
  });
});
