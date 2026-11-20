import type { MessageKey, Translate } from '../shared/i18n';
import {
  CURRENCY,
  OFFER_LIMITS,
  type Draft,
  type OfferRequest,
  type PageOffer,
  type StageId,
} from '../shared/messages';
import type { Settings } from '../shared/settings';

type WorkMode = 'Unknown' | 'Remote' | 'Hybrid' | 'OnSite';
type Period = '' | 'Hour' | 'Day' | 'Month' | 'Year';

/** Form fields as edited (text inputs hold strings). */
export interface FormValues {
  url: string;
  title: string;
  company: string;
  location: string;
  workMode: WorkMode;
  salaryMin: string;
  salaryMax: string;
  salaryCurrency: string;
  salaryPeriod: Period;
  /** '' unknown, 'gross' or 'net'. */
  salaryGross: '' | 'gross' | 'net';
  skills: string;
  description: string;
  applyUrl: string;
  stage: StageId;
  cvLanguage: '' | 'pl' | 'en';
  notes: string;
}

export type FormField = keyof FormValues;
export type FormErrors = Partial<Record<FormField, string | undefined>>;

const skillText = (offer: PageOffer) =>
  offer.skills
    .map((skill) => (skill.level ? `${skill.name} (${skill.level})` : skill.name))
    .join(', ');

/** The form for an offer read from the page, with the user's defaults. */
export function initialValues(draft: Draft, settings: Settings): FormValues {
  const offer = draft.offer;
  // The first salary of the page (several are e.g. B2B and employment contract ranges).
  const salary = offer?.salary[0];
  return {
    url: draft.url,
    title: offer?.title ?? '',
    company: offer?.company ?? '',
    location: offer?.location ?? '',
    workMode: offer?.workMode ?? 'Unknown',
    salaryMin: salary?.min === undefined ? '' : String(salary.min),
    salaryMax: salary?.max === undefined ? '' : String(salary.max),
    salaryCurrency: salary?.currency ?? '',
    salaryPeriod: salary?.period ?? '',
    salaryGross: salary?.gross === undefined ? '' : salary.gross ? 'gross' : 'net',
    skills: offer ? skillText(offer) : '',
    description: offer?.descriptionText ?? '',
    applyUrl: offer?.applyUrl ?? '',
    stage: settings.defaultStage,
    cvLanguage: settings.cvLanguage ?? '',
    notes: '',
  };
}

const isHttpUrl = (value: string) => /^https?:\/\//i.test(value) && URL.canParse(value);

/** An amount typed as "12 000" or "12000,50"; null when empty. */
export function parseAmount(value: string): number | null | 'invalid' {
  const text = value.replace(/\s/g, '').replace(',', '.');
  if (!text) {
    return null;
  }

  const amount = Number(text);
  return Number.isFinite(amount) && amount >= 0 ? amount : 'invalid';
}

/** The same rules as the API's offer validator, so a queued offer is not rejected later. */
export function validate(values: FormValues, t: Translate): FormErrors {
  const errors: FormErrors = {};
  const required = (field: 'title' | 'company') => {
    if (!values[field].trim()) {
      errors[field] = t('validation.required');
    }
  };
  required('title');
  required('company');

  const lengths: [FormField, string, number][] = [
    ['title', values.title, OFFER_LIMITS.title],
    ['company', values.company, OFFER_LIMITS.company],
    ['location', values.location, OFFER_LIMITS.location],
    ['url', values.url, OFFER_LIMITS.url],
    ['applyUrl', values.applyUrl, OFFER_LIMITS.url],
    ['notes', values.notes, OFFER_LIMITS.notes],
    // The description as sent, with the technologies added.
    ['description', toRequest(values, t).descriptionText ?? '', OFFER_LIMITS.description],
  ];
  for (const [field, value, max] of lengths) {
    if (value.trim().length > max) {
      errors[field] = t('validation.tooLong', { max });
    }
  }

  for (const field of ['url', 'applyUrl'] as const) {
    if (!errors[field] && values[field].trim() && !isHttpUrl(values[field].trim())) {
      errors[field] = t('validation.url');
    }
  }

  const amounts = [
    ['salaryMin', parseAmount(values.salaryMin)],
    ['salaryMax', parseAmount(values.salaryMax)],
  ] as const;
  for (const [field, amount] of amounts) {
    if (amount === 'invalid') {
      errors[field] = t('validation.amount');
    } else if (amount !== null && amount >= OFFER_LIMITS.salary) {
      errors[field] = t('validation.amountMax');
    }
  }

  const [[, min], [, max]] = amounts;
  if (
    !errors.salaryMin &&
    !errors.salaryMax &&
    typeof min === 'number' &&
    typeof max === 'number' &&
    min > max
  ) {
    errors.salaryMax = t('validation.salaryRange');
  }

  const currency = values.salaryCurrency.trim();
  if (currency && !CURRENCY.test(currency)) {
    errors.salaryCurrency = t('validation.currency');
  }

  return errors;
}

const orNull = (value: string) => (value.trim() ? value.trim() : null);

/** The API request; the technologies are added to the description (the API has no field for them). */
export function toRequest(values: FormValues, t: Translate): OfferRequest {
  const min = parseAmount(values.salaryMin);
  const max = parseAmount(values.salaryMax);
  const skills = values.skills.trim();
  const description = [values.description.trim(), skills ? t('description.skills', { skills }) : '']
    .filter(Boolean)
    .join('\n\n');
  const hasSalary = typeof min === 'number' || typeof max === 'number';

  return {
    url: orNull(values.url),
    title: values.title.trim(),
    company: values.company.trim(),
    location: orNull(values.location),
    workMode: values.workMode,
    salaryMin: typeof min === 'number' ? min : null,
    salaryMax: typeof max === 'number' ? max : null,
    salaryCurrency: hasSalary ? orNull(values.salaryCurrency.toUpperCase()) : null,
    salaryPeriod: hasSalary && values.salaryPeriod ? values.salaryPeriod : null,
    salaryIsGross: hasSalary && values.salaryGross ? values.salaryGross === 'gross' : null,
    descriptionText: description || null,
    applyUrl: orNull(values.applyUrl),
    cvLanguage: values.cvLanguage || null,
    notes: orNull(values.notes),
    stage: values.stage,
  };
}

/** Maps the API's validation errors (keys such as "Title" or "SalaryMax") to form fields. */
export function serverErrors(errors: Record<string, string[]>): FormErrors {
  const fields: Partial<Record<string, FormField>> = {
    url: 'url',
    title: 'title',
    company: 'company',
    location: 'location',
    salarymin: 'salaryMin',
    salarymax: 'salaryMax',
    salarycurrency: 'salaryCurrency',
    descriptiontext: 'description',
    applyurl: 'applyUrl',
    cvlanguage: 'cvLanguage',
    notes: 'notes',
  };
  const result: FormErrors = {};
  for (const [key, messages] of Object.entries(errors)) {
    const field = fields[key.toLowerCase()];
    if (field && messages[0]) {
      result[field] = messages[0];
    }
  }

  return result;
}

export const workModes: readonly WorkMode[] = ['Unknown', 'Remote', 'Hybrid', 'OnSite'];
export const periods: readonly Exclude<Period, ''>[] = ['Month', 'Hour', 'Day', 'Year'];
export const workModeKey = (mode: WorkMode): MessageKey => `workMode.${mode}`;
export const periodKey = (period: Exclude<Period, ''>): MessageKey => `period.${period}`;
