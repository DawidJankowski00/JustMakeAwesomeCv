import { clean, htmlToText } from './text';
import type { Salary, SalaryPeriod, WorkMode } from './types';

type Json = Record<string, unknown>;

const isObject = (value: unknown): value is Json =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const asArray = (value: unknown): unknown[] =>
  Array.isArray(value) ? value : value === undefined ? [] : [value];

const typeIs = (item: Json, type: string) => asArray(item['@type']).some((value) => value === type);

/** The JobPosting of the page, from any `application/ld+json` block (arrays and @graph included). */
export function findJobPosting(doc: Document): Json | null {
  for (const script of doc.querySelectorAll('script[type="application/ld+json"]')) {
    let data: unknown;
    try {
      data = JSON.parse(script.textContent);
    } catch {
      continue;
    }

    const queue = asArray(data);
    while (queue.length > 0) {
      const item = queue.shift();
      if (!isObject(item)) {
        continue;
      }

      if (typeIs(item, 'JobPosting')) {
        return item;
      }

      queue.push(...asArray(item['@graph']));
    }
  }

  return null;
}

const text = (value: unknown) => (typeof value === 'string' ? clean(value) : undefined);

const toNumber = (value: unknown): number | undefined => {
  const parsed =
    typeof value === 'number'
      ? value
      : typeof value === 'string'
        ? Number(value.replace(/[\s,]/g, ''))
        : NaN;
  return Number.isFinite(parsed) && parsed > 0 ? parsed : undefined;
};

const PERIODS: Record<string, SalaryPeriod> = {
  HOUR: 'Hour',
  DAY: 'Day',
  MONTH: 'Month',
  YEAR: 'Year',
};

export interface JobPostingFields {
  title?: string;
  company?: string;
  location?: string;
  workMode?: WorkMode;
  salary: Salary[];
  description?: string;
  applyUrl?: string;
}

/** The fields of a schema.org JobPosting the extension uses. */
export function readJobPosting(posting: Json, doc: Document): JobPostingFields {
  const organization = posting.hiringOrganization;
  const company = isObject(organization) ? text(organization.name) : text(organization);

  const places = asArray(posting.jobLocation)
    .filter(isObject)
    .map((place) => place.address)
    .filter(isObject)
    .map((address) => text(address.addressLocality) ?? text(address.addressRegion))
    .filter((place): place is string => Boolean(place));
  const location = clean([...new Set(places)].join(', '));

  const salary = asArray(posting.baseSalary)
    .filter(isObject)
    .map((base): Salary | null => {
      const value = isObject(base.value) ? base.value : base;
      const min = toNumber(value.minValue) ?? toNumber(value.value);
      const max = toNumber(value.maxValue) ?? toNumber(value.value);
      if (min === undefined && max === undefined) {
        return null;
      }

      const unit = typeof value.unitText === 'string' ? value.unitText.toUpperCase() : undefined;
      const currency = typeof base.currency === 'string' ? base.currency.toUpperCase() : undefined;
      const period = unit ? PERIODS[unit] : undefined;
      return {
        ...(min !== undefined ? { min } : {}),
        ...(max !== undefined ? { max } : {}),
        ...(currency && /^[A-Z]{3}$/.test(currency) ? { currency } : {}),
        ...(period ? { period } : {}),
      };
    })
    .filter((item): item is Salary => item !== null);

  const title = text(posting.title);
  const remote = asArray(posting.jobLocationType).some((type) => type === 'TELECOMMUTE');
  const description =
    typeof posting.description === 'string' ? descriptionText(posting.description, doc) : undefined;
  const applyUrl =
    typeof posting.url === 'string' && /^https?:\/\//i.test(posting.url) ? posting.url : undefined;

  return {
    ...(title ? { title } : {}),
    ...(company ? { company } : {}),
    ...(location ? { location } : {}),
    ...(remote ? { workMode: 'Remote' as const } : {}),
    salary,
    ...(description ? { description } : {}),
    ...(applyUrl ? { applyUrl } : {}),
  };
}

/** Descriptions are HTML; some portals (LinkedIn) escape it once more, so tags arrive as text. */
function descriptionText(html: string, doc: Document): string {
  const text = htmlToText(html, doc);
  const escapedTags = /<\/?(p|br|ul|li|strong|em|div|h[1-6])\b[^>]*>/i;
  return escapedTags.test(text) ? htmlToText(text, doc) : text;
}
