import { composeOffer, workModeFromText } from '../compose';
import { first, headerText, readableWithout, skillsAfterHeading } from '../dom';
import { parseSalaryText } from '../salary';
import type { JobSiteAdapter } from '../types';

/** Selectors (checked in the spike, 20.11.2026): update here when the portal changes its markup. */
export const SELECTORS = {
  title: 'h1',
  techStack: ['Tech stack', 'Stos technologiczny'],
  excluded: ['header', 'footer', 'nav', 'aside'],
};

const OFFER_PATH = /^\/job-offer\/[^/]+\/?$/i;

export const justJoinIt: JobSiteAdapter = {
  id: 'justjoinit',
  matches: (url) => url.hostname === 'justjoin.it' || url.hostname.endsWith('.justjoin.it'),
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
        skills: skillsAfterHeading(doc, SELECTORS.techStack),
      },
      () => readableWithout(doc, doc.querySelector('main'), SELECTORS.excluded),
    );
  },
  buttonAnchor: (doc) => first(doc, SELECTORS.title),
};
