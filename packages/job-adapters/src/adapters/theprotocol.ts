import { composeOffer, workModeFromText } from '../compose';
import { first, headerText, readableWithout, skillsAfterHeading, textAt } from '../dom';
import { parseSalaryText } from '../salary';
import type { JobSiteAdapter } from '../types';

/** Selectors (checked in the spike, 20.11.2026): update here when the portal changes its markup. */
export const SELECTORS = {
  title: '[data-test="text-offerTitle"]',
  company: '[data-test="text-offerEmployer"]',
  salary: '[data-test="text-contractSalary"], [data-test="section-contract"]',
  technologies: [
    'Technologie',
    'Technologies',
    'Technologie, których używamy',
    'Technologies we use',
  ],
  excluded: ['header', 'footer', 'nav', '[data-test="section-cookieModal"]'],
};

const OFFER_PATH = /,oferta,[a-z0-9-]+\/?$/i;

export const theProtocol: JobSiteAdapter = {
  id: 'theprotocol',
  matches: (url) => url.hostname === 'theprotocol.it' || url.hostname.endsWith('.theprotocol.it'),
  isOfferPage: (doc, url) => OFFER_PATH.test(url.pathname) && first(doc, SELECTORS.title) !== null,
  extract: (doc, url) => {
    const title = first(doc, SELECTORS.title);
    const header = headerText(title);
    const salaryText = textAt(doc, SELECTORS.salary) ?? header;
    const offer = composeOffer(
      doc,
      url,
      {
        title: title?.textContent ?? undefined,
        company: textAt(doc, SELECTORS.company),
        salary: parseSalaryText(salaryText),
        workMode: workModeFromText(header),
        skills: skillsAfterHeading(doc, SELECTORS.technologies),
      },
      () => readableWithout(doc, doc.querySelector('main'), SELECTORS.excluded),
    );

    // The structured data has no salary period: take it from the page when it says one.
    const period = parseSalaryText(salaryText)?.period;
    return period
      ? {
          ...offer,
          salary: offer.salary.map((item) => ({ ...item, period: item.period ?? period })),
        }
      : offer;
  },
  buttonAnchor: (doc) => first(doc, SELECTORS.title),
};
