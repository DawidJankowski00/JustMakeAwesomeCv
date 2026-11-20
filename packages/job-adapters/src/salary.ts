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
// "do" / "to" only as words ("5 000 PLN do 2026-12-31" is not a range either: see findRange).
const SEPARATOR = String.raw`(?:-|–|—|(?<![${L}])(?:do|to)(?![${L}]))`;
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
  start: number;
  end: number;
}

const ONLY_MIN = /(?:^|[^a-ząćęłńóśźż])(?:od|from|min\.?|minimum)\s*$/i;
const ONLY_MAX = /(?:^|[^a-ząćęłńóśźż])(?:do|up to|to|max\.?|maximum)\s*$/i;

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
  const min = parseAmount(from, Boolean(fromK ?? toK));
  const max = parseAmount(to, Boolean(toK ?? fromK));
  // A "range" going down is two unrelated numbers (an amount and a date, a count, …).
  if (min !== undefined && max !== undefined && min > max) {
    return undefined;
  }

  return { min, max, currency, start: range.index, end: range.index + range[0].length };
}

/** One amount: "od 9 500 zł" is a minimum, "do 15 000 PLN" a maximum, otherwise both. */
function single(
  text: string,
  index: number,
  length: number,
  amount: number | undefined,
  currency: string | undefined,
): Found {
  const before = text.slice(Math.max(0, index - 12), index);
  const onlyMin = ONLY_MIN.test(before);
  const onlyMax = !onlyMin && ONLY_MAX.test(before);
  return {
    min: onlyMax ? undefined : amount,
    max: onlyMin ? undefined : amount,
    currency,
    start: index,
    end: index + length,
  };
}

function findSingle(text: string): Found | undefined {
  const after = SINGLE_AFTER.exec(text);
  const before = SINGLE_BEFORE.exec(text);
  const useAfter = after !== null && (before === null || after.index <= before.index);
  if (useAfter) {
    const amount = parseAmount(after[1] ?? '', Boolean(after[2]));
    return single(text, after.index, after[0].length, amount, currencyOf(after[3]));
  }

  if (before) {
    const amount = parseAmount(before[2] ?? '', Boolean(before[3]));
    return single(text, before.index, before[0].length, amount, currencyOf(before[1]));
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

  // Period and gross/net are read only next to the amounts ("/month", "zł netto/h", "brutto
  // miesięcznie"), up to the next separator: "· Added 1 day ago" or ".NET Developer" around a salary in
  // the offer header are not about it.
  const after =
    text
      .slice(found.end)
      .split(/[·•|,;\n]/)[0]
      ?.slice(0, 30) ?? '';
  const near = `${
    text
      .slice(Math.max(0, found.start - 12), found.start)
      .split(/[·•|,;\n]/)
      .at(-1) ?? ''
  } ${text.slice(found.start, found.end)} ${after}`;
  const period = PERIOD_WORDS.find(([pattern]) =>
    pattern.test(`${text.slice(found.start, found.end)} ${after}`),
  )?.[1];
  const gross = /brutto|gross/i.test(near)
    ? true
    : /netto|(?<![.\w])net(?![\w])/i.test(near)
      ? false
      : undefined;
  return {
    ...(found.min !== undefined ? { min: found.min } : {}),
    ...(found.max !== undefined ? { max: found.max } : {}),
    ...(found.currency ? { currency: found.currency } : {}),
    ...(period ? { period } : {}),
    ...(gross !== undefined ? { gross } : {}),
  };
}
