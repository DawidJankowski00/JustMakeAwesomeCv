import { justJoinIt } from './adapters/justjoinit';
import { linkedIn } from './adapters/linkedin';
import { olx } from './adapters/olx';
import { pracaPl } from './adapters/pracapl';
import { theProtocol } from './adapters/theprotocol';
import type { JobSiteAdapter, RawOffer } from './types';

export type {
  AdapterId,
  JobSiteAdapter,
  RawOffer,
  Salary,
  SalaryPeriod,
  Skill,
  WorkMode,
} from './types';
export { parseSalaryText } from './salary';
export { MAX_DESCRIPTION } from './text';

/** The supported portals (ADR-0011). */
export const adapters: readonly JobSiteAdapter[] = [
  justJoinIt,
  theProtocol,
  olx,
  pracaPl,
  linkedIn,
];

export function findAdapter(url: URL): JobSiteAdapter | undefined {
  return adapters.find((adapter) => adapter.matches(url));
}

/** The offer open on the page, or null when the page is not a job offer of a supported portal. */
export function readOffer(doc: Document, url: URL): RawOffer | null {
  const adapter = findAdapter(url);
  return adapter?.isOfferPage(doc, url) ? adapter.extract(doc, url) : null;
}
