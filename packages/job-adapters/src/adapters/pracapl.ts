import { composeOffer, workModeFromText } from '../compose';
import { first, headerText, readableWithout, skillsAfterHeading, textAt } from '../dom';
import { parseSalaryText } from '../salary';
import type { JobSiteAdapter } from '../types';

/** Selectors (checked in the spike, 20.11.2026): update here when the portal changes its markup. */
export const SELECTORS = {
  title: '.app-offer__title',
  company: '.app-offer__employer-data span, .app-offer__employer-data',
  salary: '.app-offer__salary',
  container: '.app-offer',
  technologies: ['Technologie', 'Wymagane technologie', 'Technologies'],
  excluded: ['header', 'footer', 'nav'],
};

const OFFER_PATH = /_\d+\.html$/i;

export const pracaPl: JobSiteAdapter = {
  id: 'pracapl',
  matches: (url) => url.hostname === 'praca.pl' || url.hostname.endsWith('.praca.pl'),
  isOfferPage: (doc, url) => OFFER_PATH.test(url.pathname) && first(doc, SELECTORS.title) !== null,
  extract: (doc, url) => {
    const title = first(doc, SELECTORS.title);
    const header = headerText(title);
    return composeOffer(
      doc,
      url,
      {
        title: title?.textContent ?? undefined,
        company: textAt(doc, SELECTORS.company),
        salary: parseSalaryText(textAt(doc, SELECTORS.salary) ?? header),
        workMode: workModeFromText(header),
        skills: skillsAfterHeading(doc, SELECTORS.technologies),
      },
      () => readableWithout(doc, doc.querySelector(SELECTORS.container), SELECTORS.excluded),
    );
  },
  buttonAnchor: (doc) => first(doc, SELECTORS.title),
};
