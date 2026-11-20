import type { OfferSource } from '@jmac/offer-url';

export type AdapterId = 'justjoinit' | 'theprotocol' | 'olx' | 'pracapl' | 'linkedin';

export type WorkMode = 'Remote' | 'Hybrid' | 'OnSite';
export type SalaryPeriod = 'Hour' | 'Day' | 'Month' | 'Year';

export interface Salary {
  min?: number;
  max?: number;
  currency?: string;
  period?: SalaryPeriod;
  gross?: boolean;
}

export interface Skill {
  name: string;
  level?: string;
}

/** Fields a value can come from, best first: structured data, the portal's markup, plain text. */
export type Origin = 'jsonld' | 'dom' | 'text';

/**
 * The offer as read from the page: untrusted text, to be checked and completed by the user (and later by
 * the AI in the API). Never contains personal data of recruiters or other people.
 */
export interface RawOffer {
  url: string;
  source: OfferSource;
  externalId: string | null;
  applyUrl?: string;
  title?: string;
  company?: string;
  location?: string;
  workMode?: WorkMode;
  salary: Salary[];
  skills: Skill[];
  /** Cleaned description text, at most MAX_DESCRIPTION characters. */
  descriptionText: string;
  /** How sure the adapter is about each field (0–1). */
  confidence: Partial<
    Record<'title' | 'company' | 'location' | 'salary' | 'skills' | 'description', number>
  >;
}

export interface JobSiteAdapter {
  id: AdapterId;
  /** Whether the adapter handles pages of this site. */
  matches: (url: URL) => boolean;
  /** Whether the page shows one job offer (not a list or another page of the portal). */
  isOfferPage: (doc: Document, url: URL) => boolean;
  /** Reads the offer the user has open; called only after the user asked to save it. */
  extract: (doc: Document, url: URL) => RawOffer;
  /** Where the "Save" button goes; null → floating button. */
  buttonAnchor: (doc: Document) => Element | null;
}
