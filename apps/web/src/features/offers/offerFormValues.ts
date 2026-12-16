import type {
  OfferDetails,
  OfferExtraction,
  SalaryPeriod,
  UpdateOfferRequest,
  WorkMode,
} from './api';

/** Form values (text inputs hold strings; numbers are parsed on submit). */
export interface OfferFormValues {
  url: string;
  title: string;
  company: string;
  location: string;
  workMode: WorkMode;
  seniority: string;
  contractTypes: string;
  salaryMin: string;
  salaryMax: string;
  salaryCurrency: string;
  salaryPeriod: SalaryPeriod | '';
  description: string;
  notes: string;
  cvLanguage: string;
}

export const emptyOfferForm = (url = ''): OfferFormValues => ({
  url,
  title: '',
  company: '',
  location: '',
  workMode: 'Unknown',
  seniority: '',
  contractTypes: '',
  salaryMin: '',
  salaryMax: '',
  salaryCurrency: 'PLN',
  salaryPeriod: 'Month',
  description: '',
  notes: '',
  cvLanguage: '',
});

/** The optional fields that count as filled in; a currency or a period says nothing without an amount. */
const OPTIONAL_FIELDS = [
  'location',
  'workMode',
  'seniority',
  'contractTypes',
  'salaryMin',
  'salaryMax',
  'cvLanguage',
  'description',
  'notes',
] as const satisfies readonly (keyof OfferFormValues)[];

/** How many optional fields hold something. */
export function countOptional(form: OfferFormValues): number {
  const empty = emptyOfferForm();
  return OPTIONAL_FIELDS.filter((name) => form[name].trim() !== empty[name]).length;
}

/** Whether a field is one of the optional ones. */
export const isOptional = (name: keyof OfferFormValues) =>
  (OPTIONAL_FIELDS as readonly (keyof OfferFormValues)[]).includes(name);

export const offerToForm = (offer: OfferDetails): OfferFormValues => ({
  url: offer.sourceUrl ?? '',
  title: offer.title,
  company: offer.company,
  location: offer.location ?? '',
  workMode: offer.workMode,
  seniority: offer.seniority ?? '',
  contractTypes: offer.contractTypes ?? '',
  salaryMin: offer.salaryMin === null ? '' : String(offer.salaryMin),
  salaryMax: offer.salaryMax === null ? '' : String(offer.salaryMax),
  // The selects show these defaults, so the values must hold them too (they are sent only with a salary).
  salaryCurrency: offer.salaryCurrency ?? 'PLN',
  salaryPeriod: offer.salaryPeriod ?? 'Month',
  description: offer.descriptionText ?? '',
  notes: offer.notes ?? '',
  cvLanguage: offer.cvLanguage ?? '',
});

const text = (value: string) => (value.trim() ? value.trim() : null);
const amount = (value: string) => {
  const parsed = Number(value.replace(/\s/g, '').replace(',', '.'));
  return value.trim() && Number.isFinite(parsed) && parsed >= 0 ? parsed : null;
};

/** The fields the API accepts when creating or updating an offer. */
export function formToRequest(form: OfferFormValues, offer?: OfferDetails): UpdateOfferRequest {
  const hasSalary = amount(form.salaryMin) !== null || amount(form.salaryMax) !== null;
  return {
    url: text(form.url),
    title: form.title.trim(),
    company: form.company.trim(),
    location: text(form.location),
    workMode: form.workMode,
    seniority: text(form.seniority),
    contractTypes: text(form.contractTypes),
    salaryMin: amount(form.salaryMin),
    salaryMax: amount(form.salaryMax),
    salaryCurrency: hasSalary ? text(form.salaryCurrency.toUpperCase()) : null,
    salaryPeriod: hasSalary && form.salaryPeriod ? form.salaryPeriod : null,
    salaryIsGross: offer?.salaryIsGross ?? null,
    descriptionText: text(form.description),
    // Markdown from an import stays as it was; the form edits the plain text.
    descriptionMarkdown: offer?.descriptionMarkdown ?? null,
    applyUrl: offer?.applyUrl ?? null,
    cvLanguage: form.cvLanguage === 'pl' || form.cvLanguage === 'en' ? form.cvLanguage : null,
    expiresAt: offer?.expiresAt ?? null,
    notes: text(form.notes),
    rating: offer?.rating ?? null,
  };
}

/**
 * Fills the form from an AI extraction, but only the fields the user has not filled in: what the user
 * typed always wins. The pasted text becomes the description when there is none. Returns the new
 * values and the names of the fields that were filled.
 */
export function applyExtraction(
  form: OfferFormValues,
  extraction: OfferExtraction,
  text: string,
): { form: OfferFormValues; filled: (keyof OfferFormValues)[] } {
  const next = { ...form };
  const filled: (keyof OfferFormValues)[] = [];
  const fill = (name: keyof OfferFormValues, value: string | null | undefined, empty = '') => {
    if (value && next[name].trim() === empty) {
      (next as Record<keyof OfferFormValues, string>)[name] = value;
      filled.push(name);
    }
  };

  fill('title', extraction.title);
  fill('company', extraction.company);
  fill('location', extraction.location);
  fill('workMode', extraction.workMode === 'Unknown' ? null : extraction.workMode, 'Unknown');
  fill('seniority', extraction.seniority);
  fill('contractTypes', extraction.contractTypes);

  // Currency and period belong to the amounts: set them only together with the amounts.
  if (!form.salaryMin.trim() && !form.salaryMax.trim()) {
    fill('salaryMin', extraction.salaryMin === null ? null : String(extraction.salaryMin));
    fill('salaryMax', extraction.salaryMax === null ? null : String(extraction.salaryMax));
    if (filled.includes('salaryMin') || filled.includes('salaryMax')) {
      next.salaryCurrency = extraction.salaryCurrency ?? next.salaryCurrency;
      next.salaryPeriod = extraction.salaryPeriod ?? next.salaryPeriod;
    }
  }

  fill('description', text.trim());
  return { form: next, filled };
}
