import {
  applyProposal,
  batches,
  missingTexts,
  targetOf,
  MAX_TEXTS,
  MAX_TOTAL,
} from './translation';
import type { EntryValues } from './values';

const form = (): EntryValues => ({
  fields: { name: 'Budget', descriptionPl: '', descriptionEn: 'Splits bills' },
  flags: {},
  items: [
    { key: 'a', id: 'a', textPl: 'Napisałem testy', textEn: '', kind: 'Feature' },
    { key: 'b', id: 'b', textPl: 'Gotowe', textEn: 'Done', kind: 'Feature' },
    { key: 'c', id: 'c', textPl: '', textEn: 'Deployed it', kind: 'Feature' },
  ],
});

describe('texts in one language only', () => {
  it('finds every text with one language and where its proposal goes', () => {
    const value = form();
    const missing = missingTexts(value);

    expect(missing).toEqual([
      { key: 'f:descriptionEn', from: 'en', text: 'Splits bills' },
      { key: 'i:a:pl', from: 'pl', text: 'Napisałem testy' },
      { key: 'i:c:en', from: 'en', text: 'Deployed it' },
    ]);
    expect(missing.map((m) => targetOf(value, m.key))).toEqual([
      'descriptionPl',
      'items.0.en',
      'items.2.pl',
    ]);
  });

  it('puts a proposal only into a text that is still empty', () => {
    const value = applyProposal(
      applyProposal(form(), 'f:descriptionEn', 'Dzieli rachunki'),
      'i:a:pl',
      'Wrote the tests',
    );
    expect(value.fields.descriptionPl).toBe('Dzieli rachunki');
    expect(value.items[0]?.textEn).toBe('Wrote the tests');

    // Typed by the user while the AI was asked: kept.
    const start = form();
    const typed: EntryValues = {
      ...start,
      fields: { ...start.fields, descriptionPl: 'Moje słowa' },
      items: start.items.map((row) => (row.key === 'a' ? { ...row, textEn: 'My own words' } : row)),
    };
    const kept = applyProposal(
      applyProposal(typed, 'i:a:pl', 'Wrote the tests'),
      'f:descriptionEn',
      'X',
    );
    expect(kept.items[0]?.textEn).toBe('My own words');
    expect(kept.fields.descriptionPl).toBe('Moje słowa');
  });

  it('splits many texts into requests within the limits of the API', () => {
    const many = Array.from({ length: MAX_TEXTS + 1 }, (_, i) => ({ text: `t${String(i)}` }));
    expect(batches(many).map((b) => b.length)).toEqual([MAX_TEXTS, 1]);

    const long = [{ text: 'x'.repeat(MAX_TOTAL - 10) }, { text: 'y'.repeat(20) }, { text: 'z' }];
    expect(batches(long).map((b) => b.length)).toEqual([1, 2]);
  });
});
