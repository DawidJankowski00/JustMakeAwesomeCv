import type { Salary, SalaryPeriod } from './types';

const CURRENCIES: Record<string, string> = {
  pln: 'PLN',
  zł: 'PLN',
  zl: 'PLN',
  eur: 'EUR',
  '€': 'EUR',
  usd: 'USD',
  $: 'USD',
  gbp: 'GBP',
  '£': 'GBP',
  chf: 'CHF',
};

const L = 'a-ząćęłńóśźż';
const word = (alternatives: string) =>
  new RegExp(String.raw`(^|[^${L}])(${alternatives})([^${L}]|$)`, 'i');

const PERIOD_WORDS: [RegExp, SalaryPeriod][] = [
  [word(String.raw`h|hour|hr|godz\.?|godzin[aęy]?|godzinowo`), 'Hour'],
  [word(String.raw`day|dzień|dzien|dzienn[${L}]*|md`), 'Day'],
  [word(String.raw`month|mo|mth|mies\.?|miesi[${L}]*|mc`), 'Month'],
  [word(String.raw`year|yr|rok|roczn[${L}]*`), 'Year'],
];

// A currency word or sign, not part of a longer word ("zł", "PLN", "€", …).
const C = String.raw`(?:(?<![${L}])(?:pln|zł|zl|eur|usd|gbp|chf)(?![${L}])|€|\$|£)`;
// An amount: "15 000", "15,000.00", "15.000", "18.5", "120", optionally followed by "k".
const N = String.raw`(\d{1,3}(?:[ ,.]\d{3})+(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?)\s*(k)?`;
const SEPARATOR = String.raw`(?:-|–|—|do|to)`;
const UNIT = String.raw`(?:\s*\/\s*[${L}.]+)?`;

const RANGE = new RegExp(
  String.raw`(${C})?\s*${N}\s*(${C})?${UNIT}\s*${SEPARATOR}\s*(${C})?\s*${N}\s*(${C})?`,
  'i',
);
const SINGLE_AFTER = new RegExp(String.raw`${N}\s*(${C})`, 'i');
const SINGLE_BEFORE = new RegExp(String.raw`(${C})\s*${N}`, 'i');

/** "15 000", "15,000.00", "15.000,50", "18.5" (+ "k") → a whole number. */
function parseAmount(value: string, thousands: boolean): number | undefined {
  let digits = value.replace(/\s/g, '');
  const comma = digits.lastIndexOf(',');
  const dot = digits.lastIndexOf('.');
  if (comma >= 0 && dot >= 0) {
    digits = comma > dot ? digits.replace(/\./g, '').replace(',', '.') : digits.replace(/,/g, '');
  } else if (comma >= 0) {
    digits = /,\d{3}$/.test(digits) ? digits.replace(/,/g, '') : digits.replace(',', '.');
  } else if (dot >= 0 && /\.\d{3}$/.test(digits) && !thousands) {
    digits = digits.replace(/\./g, '');
  }

  const parsed = Number(digits) * (thousands ? 1000 : 1);
  return Number.isFinite(parsed) && parsed > 0 ? Math.round(parsed) : undefined;
}

const currencyOf = (...values: (string | undefined)[]) => {
  const found = values.find((value) => value !== undefined && value !== '');
  return found ? CURRENCIES[found.toLowerCase()] : undefined;
};

interface Found {
  min: number | undefined;
  max: number | undefined;
  currency: string | undefined;
  end: number;
}

function findRange(text: string): Found | undefined {
  const range = RANGE.exec(text);
  if (!range) {
    return undefined;
  }

  const [, c1, from = '', fromK, c2, c3, to = '', toK, c4] = range;
  const currency = currencyOf(c1, c2, c3, c4);
  if (!currency) {
    return undefined;
  }

  // "18k-25k": each side its own "k"; "18-25k": the "k" applies to both.
  return {
    min: parseAmount(from, Boolean(fromK ?? toK)),
    max: parseAmount(to, Boolean(toK ?? fromK)),
    currency,
    end: range.index + range[0].length,
  };
}

function findSingle(text: string): Found | undefined {
  const after = SINGLE_AFTER.exec(text);
  const before = SINGLE_BEFORE.exec(text);
  const useAfter = after !== null && (before === null || after.index <= before.index);
  if (useAfter) {
    const amount = parseAmount(after[1] ?? '', Boolean(after[2]));
    return {
      min: amount,
      max: amount,
      currency: currencyOf(after[3]),
      end: after.index + after[0].length,
    };
  }

  if (before) {
    const amount = parseAmount(before[2] ?? '', Boolean(before[3]));
    return {
      min: amount,
      max: amount,
      currency: currencyOf(before[1]),
      end: before.index + before[0].length,
    };
  }

  return undefined;
}

/**
 * A salary written on the page, e.g. "15 000 – 20 000 PLN/month", "120-150 zł netto/h", "18k-25k PLN",
 * "$120K/yr - $150K/yr", "PLN 15,000.00/month". Undefined without an amount next to a currency.
 */
export function parseSalaryText(input: string | null | undefined): Salary | undefined {
  const text = input?.replace(/[^\S\n]+/g, ' ').trim();
  if (!text) {
    return undefined;
  }

  const found = findRange(text) ?? findSingle(text);
  if (!found || (found.min === undefined && found.max === undefined)) {
    return undefined;
  }

  // The period follows the amounts ("/month", "zł/h", "miesięcznie"): look at the rest of the line.
  const rest = text.slice(Math.max(0, found.end - 12)).split('\n')[0] ?? '';
  const period = PERIOD_WORDS.find(([pattern]) => pattern.test(rest))?.[1];
  const gross = /brutto|gross/i.test(text) ? true : /netto|\bnet\b/i.test(text) ? false : undefined;
  return {
    ...(found.min !== undefined ? { min: found.min } : {}),
    ...(found.max !== undefined ? { max: found.max } : {}),
    ...(found.currency ? { currency: found.currency } : {}),
    ...(period ? { period } : {}),
    ...(gross !== undefined ? { gross } : {}),
  };
}
