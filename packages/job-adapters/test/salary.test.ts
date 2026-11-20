import { describe, expect, it } from 'vitest';
import { parseSalaryText } from '../src/salary';

describe('salary written on a page', () => {
  it.each([
    ['15 000 - 20 000 PLN/month', { min: 15000, max: 20000, currency: 'PLN', period: 'Month' }],
    [
      '18 000 – 24 000 zł netto (+ VAT) / mies.',
      { min: 18000, max: 24000, currency: 'PLN', period: 'Month', gross: false },
    ],
    [
      '8 000 – 10 000 zł brutto / mies.',
      { min: 8000, max: 10000, currency: 'PLN', period: 'Month', gross: true },
    ],
    ['120-150 zł netto/h', { min: 120, max: 150, currency: 'PLN', period: 'Hour', gross: false }],
    ['18k-25k PLN', { min: 18000, max: 25000, currency: 'PLN' }],
    ['$120K/yr - $150K/yr', { min: 120000, max: 150000, currency: 'USD', period: 'Year' }],
    [
      'PLN 15,000.00/month - PLN 20,000.00/month',
      { min: 15000, max: 20000, currency: 'PLN', period: 'Month' },
    ],
    [
      'od 9 500 zł brutto miesięcznie',
      { min: 9500, currency: 'PLN', period: 'Month', gross: true },
    ],
    ['5.000 - 6.500 EUR', { min: 5000, max: 6500, currency: 'EUR' }],
    ['800 – 1 000 zł / dzień', { min: 800, max: 1000, currency: 'PLN', period: 'Day' }],
    // Only the words next to the amounts count: not .NET, not the publication date.
    [
      'Senior .NET Developer 18 000 - 24 000 PLN/month',
      { min: 18000, max: 24000, currency: 'PLN', period: 'Month' },
    ],
    ['18 000 - 24 000 PLN · Added 1 day ago', { min: 18000, max: 24000, currency: 'PLN' }],
    ['.NET · 15 000 PLN brutto', { min: 15000, max: 15000, currency: 'PLN', gross: true }],
    // A maximum, a minimum, and a number that is not part of a range.
    ['do 15 000 PLN', { max: 15000, currency: 'PLN' }],
    ['up to 20k EUR', { max: 20000, currency: 'EUR' }],
    ['5 000 PLN do 2026-12-31', { min: 5000, max: 5000, currency: 'PLN' }],
  ])('%s', (text, expected) => {
    expect(parseSalaryText(text)).toEqual(expected);
  });

  it.each(['Undisclosed Salary', 'Wynagrodzenie do negocjacji', '3 years of experience', '', null])(
    'finds no salary in %j',
    (text) => {
      expect(parseSalaryText(text)).toBeUndefined();
    },
  );
});
