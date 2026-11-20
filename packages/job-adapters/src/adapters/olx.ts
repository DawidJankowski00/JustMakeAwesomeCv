import { composeOffer, workModeFromText } from '../compose';
import { first, headerText, readableWithout, textAt } from '../dom';
import { parseSalaryText } from '../salary';
import type { JobSiteAdapter } from '../types';

/** Selectors (checked in the spike, 20.11.2026): update here when the portal changes its markup. */
export const SELECTORS = {
  title: '[data-testid="offer_title"]',
  container: '[data-testid="job-ad-desktop-container"]',
  description: '[data-testid="ad_description"], [data-cy="ad_description"]',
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

export const olx: JobSiteAdapter = {
  id: 'olx',
  matches: (url) =>
    (url.hostname === 'olx.pl' || url.hostname.endsWith('.olx.pl')) &&
    /\/(praca|oferta\/praca)\//.test(url.pathname),
  isOfferPage: (doc, url) => OFFER_PATH.test(url.pathname) && first(doc, SELECTORS.title) !== null,
  extract: (doc, url) => {
    const title = first(doc, SELECTORS.title);
    const header = headerText(title);
    return composeOffer(
      doc,
      url,
      {
        title: title?.textContent ?? undefined,
        salary: parseSalaryText(header),
        workMode: workModeFromText(header),
        description: textAt(doc, SELECTORS.description),
      },
      () => readableWithout(doc, doc.querySelector(SELECTORS.container), SELECTORS.excluded),
    );
  },
  buttonAnchor: (doc) => first(doc, SELECTORS.title),
};
