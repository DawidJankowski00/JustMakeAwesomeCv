import { parseOfferUrl } from '@jmac/offer-url';
import { findJobPosting, readJobPosting } from './jsonld';
import { clean, normalizeText } from './text';
import type { RawOffer, Salary, Skill, WorkMode } from './types';

/** What a portal's own markup adds; each value overrides the structured data only when given. */
export interface DomFields {
  title?: string | undefined;
  company?: string | undefined;
  location?: string | undefined;
  workMode?: WorkMode | undefined;
  salary?: Salary | undefined;
  skills?: Skill[] | undefined;
  description?: string | undefined;
  applyUrl?: string | undefined;
}

const CONFIDENCE = { jsonld: 0.95, dom: 0.8, text: 0.5 } as const;

/**
 * Builds the offer: JSON-LD JobPosting first (when the page has one), then the portal's markup, then the
 * fallback description. The URL gives the portal and the posting ID (same rules as the API).
 */
export function composeOffer(
  doc: Document,
  url: URL,
  dom: DomFields,
  fallbackDescription: () => string,
): RawOffer {
  const posting = findJobPosting(doc);
  const ld = posting ? readJobPosting(posting, doc) : { salary: [] as Salary[] };
  const parsed = parseOfferUrl(url.href);
  const confidence: RawOffer['confidence'] = {};
  const pick = <T>(
    field: keyof RawOffer['confidence'],
    fromLd: T | undefined,
    fromDom: T | undefined,
  ) => {
    if (fromLd !== undefined) {
      confidence[field] = CONFIDENCE.jsonld;
      return fromLd;
    }

    if (fromDom !== undefined) {
      confidence[field] = CONFIDENCE.dom;
      return fromDom;
    }

    return undefined;
  };

  const title = pick('title', ld.title, clean(dom.title));
  const company = pick('company', ld.company, clean(dom.company));
  const location = pick('location', ld.location, clean(dom.location));
  const salary = ld.salary.length > 0 ? ld.salary : dom.salary ? [dom.salary] : [];
  if (salary.length > 0) {
    confidence.salary = ld.salary.length > 0 ? CONFIDENCE.jsonld : CONFIDENCE.dom;
  }

  const skills = dedupeSkills(dom.skills ?? []);
  if (skills.length > 0) {
    confidence.skills = CONFIDENCE.dom;
  }

  let description = ld.description
    ? normalizeText(ld.description)
    : dom.description
      ? normalizeText(dom.description)
      : '';
  if (description) {
    confidence.description = ld.description ? CONFIDENCE.jsonld : CONFIDENCE.dom;
  } else {
    description = fallbackDescription();
    if (description) {
      confidence.description = CONFIDENCE.text;
    }
  }

  const workMode = dom.workMode ?? ld.workMode;
  const applyUrl = dom.applyUrl ?? ld.applyUrl;
  return {
    url: parsed?.normalized ?? url.href,
    source: parsed?.source ?? 'Other',
    externalId: parsed?.externalId ?? null,
    ...(title ? { title } : {}),
    ...(company ? { company } : {}),
    ...(location ? { location } : {}),
    ...(workMode ? { workMode } : {}),
    ...(applyUrl ? { applyUrl } : {}),
    salary,
    skills,
    descriptionText: description,
    confidence,
  };
}

function dedupeSkills(skills: Skill[]): Skill[] {
  const seen = new Set<string>();
  return skills
    .map((skill) => ({ ...skill, name: clean(skill.name, 80) ?? '' }))
    .filter((skill) => {
      const key = skill.name.toLowerCase();
      if (!key || seen.has(key)) {
        return false;
      }

      seen.add(key);
      return true;
    })
    .slice(0, 60);
}

/** Work mode from words on the page (English and Polish). */
export function workModeFromText(text: string | null | undefined): WorkMode | undefined {
  const value = text?.toLowerCase() ?? '';
  if (/\b(hybrid|hybrydow\w*)\b/.test(value)) return 'Hybrid';
  if (/\b(fully remote|remote|zdaln\w*|praca zdalna)\b/.test(value)) return 'Remote';
  if (/\b(on-?site|office|stacjonarn\w*|w biurze)\b/.test(value)) return 'OnSite';
  return undefined;
}
