import { composeOffer, workModeFromText } from '../compose';
import { first, headerText, readableWithout, without } from '../dom';
import { parseSalaryText } from '../salary';
import { clean, textOf } from '../text';
import type { JobSiteAdapter } from '../types';

/** Selectors (checked in the spike, 20.11.2026): update here when the portal changes its markup. */
export const SELECTORS = {
  title: '[data-testid="offer_title"]',
  container: '[data-testid="job-ad-desktop-container"]',
  description: '[data-testid="ad_description"], [data-cy="ad_description"]',
  /** The advertiser's name: compared with the company (see below), never put into the offer. */
  advertiser: '[data-testid="user-profile-user-name"]',
  // Private advertisers' names and profiles: never read (people's personal data).
  excluded: [
    '[data-testid="user-profile-user-name"]',
    '[data-testid^="user-profile"]',
    '[data-testid="trader-title"]',
    '[data-testid="member-since"]',
    '[data-testid="lastSeenBox"]',
    '[data-testid="job-ad-asidebox"]',
    '[data-testid="contact-bar-actions-skeleton"]',
    'header',
    'footer',
  ],
};

const OFFER_PATH = /-ID[a-z0-9]+\.html$/i;
/** Job ads: the jobs section, or the "Praca" category (CID4) in OLX's generic ad URLs. */
const JOBS = /\/(praca|oferta\/praca)\/|-CID4-ID[a-z0-9]+\.html$/i;

export const olx: JobSiteAdapter = {
  id: 'olx',
  matches: (url) =>
    (url.hostname === 'olx.pl' || url.hostname.endsWith('.olx.pl')) && JOBS.test(url.pathname),
  isOfferPage: (doc, url) => OFFER_PATH.test(url.pathname) && first(doc, SELECTORS.title) !== null,
  extract: (doc, url) => {
    // Everything is read from a copy of the ad without the advertiser's blocks.
    const visible = without(first(doc, SELECTORS.container) ?? doc.body, SELECTORS.excluded);
    const title = first(visible, SELECTORS.title) ?? first(doc, SELECTORS.title);
    const header = headerText(first(visible, SELECTORS.title));
    const description = textOf(first(visible, SELECTORS.description));
    const offer = composeOffer(
      doc,
      url,
      {
        title: title?.textContent ?? undefined,
        salary: parseSalaryText(header),
        workMode: workModeFromText(header),
        description: description || undefined,
      },
      () => readableWithout(doc, first(doc, SELECTORS.container), SELECTORS.excluded),
    );

    // A private person posting an ad may appear as the "hiring organization": then there is no company.
    const advertiser = clean(first(doc, SELECTORS.advertiser)?.textContent)?.toLowerCase();
    if (advertiser && offer.company?.toLowerCase() === advertiser) {
      const withoutPerson = { ...offer, confidence: { ...offer.confidence } };
      delete withoutPerson.company;
      delete withoutPerson.confidence.company;
      return withoutPerson;
    }

    return offer;
  },
  buttonAnchor: (doc) => first(doc, SELECTORS.title),
};
