import { parseOfferUrl } from '@jmac/offer-url';
import { composeOffer, workModeFromText } from '../compose';
import { first, readableWithout, textAt, without, words } from '../dom';
import { parseSalaryText } from '../salary';
import { textOf } from '../text';
import type { JobSiteAdapter } from '../types';

/**
 * LinkedIn (ADR-0011): only the job the user has open, read from the page already on screen and only when
 * the user asks to save it. Nothing is requested from LinkedIn, nothing on the page is clicked, and no
 * personal data of other people (hiring team, poster, connections) is read. Class names change often:
 * semantic anchors first, then known classes; update here after a layout change.
 */
export const SELECTORS = {
  /** The job details: the full job page or the details pane next to search results. */
  container:
    '.jobs-search__job-details--container, .jobs-details, .job-view-layout, .top-card-layout, main',
  title:
    '.job-details-jobs-unified-top-card__job-title, .jobs-unified-top-card__job-title, .top-card-layout__title, h1',
  company:
    '.job-details-jobs-unified-top-card__company-name a, .jobs-unified-top-card__company-name a, .topcard__org-name-link, a[href*="/company/"]',
  location:
    '.job-details-jobs-unified-top-card__primary-description-container .tvm__text, .jobs-unified-top-card__bullet, .topcard__flavor--bullet',
  insights:
    '.job-details-preferences-and-skills, .job-details-jobs-unified-top-card__job-insight, .jobs-unified-top-card__workplace-type, .description__job-criteria-list',
  salary: '#SALARY, .compensation__salary, .salary',
  /** In order of preference: the bare text of the job before the containers around it. */
  description: [
    '#job-details',
    '.jobs-description-content__text',
    '.show-more-less-html__markup',
    '.jobs-description__content',
    '.description__text',
  ],
  /** People: never read (hiring team, job poster, people you know, recruiter messages). */
  excluded: [
    '.hirer-card__container',
    '.hirer-card',
    '.job-details-people-who-can-help__section',
    '.jobs-poster',
    '[class*="hiring-team"]',
    '[class*="people-who-can-help"]',
    '.message-the-recruiter',
    '.jobs-premium-applicant-insights',
    '.jobs-company__box',
    '.base-main-card',
    '.job-details-connections-card',
  ],
};

export const linkedIn: JobSiteAdapter = {
  id: 'linkedin',
  matches: (url) => url.hostname === 'linkedin.com' || url.hostname.endsWith('.linkedin.com'),
  // A job is open when the URL names one (/jobs/view/<id>/ or ?currentJobId=<id>) and its title is shown.
  // Only job pages: a currentJobId on a profile or company page must not make it an offer (its h1 would
  // be a person's or a company's name).
  isOfferPage: (doc, url) =>
    /^\/jobs\//i.test(url.pathname) &&
    parseOfferUrl(url.href)?.externalId != null &&
    first(doc, SELECTORS.title) !== null,
  extract: (doc, url) => {
    const container = first(doc, SELECTORS.container) ?? doc.body;
    const visible = without(container, SELECTORS.excluded);
    const insights = words(first(visible, SELECTORS.insights));
    const description = SELECTORS.description
      .map((selector) => first(visible, selector))
      .find((element) => element !== null);
    return composeOffer(
      doc,
      url,
      {
        title: textAt(visible, SELECTORS.title),
        company: textAt(visible, SELECTORS.company),
        location: textAt(visible, SELECTORS.location),
        workMode: workModeFromText(insights),
        salary: parseSalaryText(textAt(visible, SELECTORS.salary)),
        description: description ? textOf(description) : undefined,
      },
      () => readableWithout(doc, container, SELECTORS.excluded),
    );
  },
  buttonAnchor: (doc) => first(first(doc, SELECTORS.container) ?? doc, SELECTORS.title),
};
