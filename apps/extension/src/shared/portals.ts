/**
 * Pages the content script runs on: the supported portals only (ADR-0011). The script does nothing
 * until it recognizes a job offer page, and reads the offer only when the user asks to save it.
 */
export const portalMatches = [
  'https://*.justjoin.it/*',
  'https://*.theprotocol.it/*',
  'https://*.olx.pl/*',
  'https://*.praca.pl/*',
  'https://*.linkedin.com/*',
];
