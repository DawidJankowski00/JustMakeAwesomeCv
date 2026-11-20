import type { OfferDetails, SalaryPeriod, UpdateOfferRequest, WorkMode } from './api';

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
