/**
 * A job offer URL in canonical form, used for duplicate detection. The same rules as `OfferUrl` in the
 * API (Jmac.SharedKernel); both are tested with `tests/fixtures/url-normalization.json`.
 */
export type OfferSource =
  'Other' | 'Manual' | 'JustJoinIt' | 'TheProtocol' | 'Olx' | 'PracaPl' | 'LinkedIn';

export interface OfferUrl {
  normalized: string;
  source: OfferSource;
  /** The posting ID on the portal, when the URL contains one. */
  externalId: string | null;
}

const TRACKING = new Set([
  'fbclid',
  'gclid',
  'dclid',
  'msclkid',
  'ref',
  'refid',
  'trk',
  'trackingid',
  'src',
  'source',
  'mc_cid',
  'mc_eid',
  '_ga',
  'igshid',
  'si',
]);

const isTracking = (key: string) => key.startsWith('utm_') || TRACKING.has(key);

const decode = (value: string) => {
  try {
    return decodeURIComponent(value);
  } catch {
    return value;
  }
};

/** Query pairs as the API reads them: keys unescaped and lower-cased, values kept as they are. */
function parseQuery(search: string): [string, string][] {
  return search
    .replace(/^\?/, '')
    .split('&')
    .filter((part) => part.length > 0)
    .map((part): [string, string] => {
      const separator = part.indexOf('=');
      const key = decode(separator < 0 ? part : part.slice(0, separator)).toLowerCase();
      return [key, separator < 0 ? '' : part.slice(separator + 1)];
    });
}

const onHost = (host: string, domain: string) => host === domain || host.endsWith(`.${domain}`);

const JUSTJOINIT = /^\/job-offer\/([^/]+)$/i;
const THEPROTOCOL = /,oferta,([a-z0-9-]+)$/i;
const OLX = /-ID([a-z0-9]+)\.html$/i;
const PRACAPL = /_(\d+)\.html$/i;
const LINKEDIN = /^\/jobs\/view\/(?:[^/]*-)?(\d{6,})$/i;
const LINKEDIN_ID = /^\d{6,}$/;

function identify(
  host: string,
  path: string,
  query: [string, string][],
): { source: OfferSource; externalId: string | null } {
  if (onHost(host, 'justjoin.it')) {
    return { source: 'JustJoinIt', externalId: JUSTJOINIT.exec(path)?.[1]?.toLowerCase() ?? null };
  }

  if (onHost(host, 'theprotocol.it')) {
    return {
      source: 'TheProtocol',
      externalId: THEPROTOCOL.exec(path)?.[1]?.toLowerCase() ?? null,
    };
  }

  if (onHost(host, 'olx.pl')) {
    return { source: 'Olx', externalId: OLX.exec(path)?.[1]?.toUpperCase() ?? null };
  }

  if (onHost(host, 'praca.pl')) {
    return { source: 'PracaPl', externalId: PRACAPL.exec(path)?.[1] ?? null };
  }

  if (onHost(host, 'linkedin.com')) {
    const fromPath = LINKEDIN.exec(path)?.[1];
    if (fromPath) {
      return { source: 'LinkedIn', externalId: fromPath };
    }

    const current = query.find(([key]) => key === 'currentjobid')?.[1];
    return {
      source: 'LinkedIn',
      externalId: current !== undefined && LINKEDIN_ID.test(current) ? current : null,
    };
  }

  return { source: 'Other', externalId: null };
}

/** Parses and normalizes an absolute http(s) URL; null for anything else. */
export function parseOfferUrl(value: string | null | undefined): OfferUrl | null {
  const text = value?.trim();
  if (!text) {
    return null;
  }

  let url: URL;
  try {
    url = new URL(text);
  } catch {
    return null;
  }

  if (url.protocol !== 'http:' && url.protocol !== 'https:') {
    return null;
  }

  const host = url.hostname.toLowerCase().replace(/^www\./, '');
  const path = url.pathname.replace(/\/+$/, '');
  const query = parseQuery(url.search);
  const { source, externalId } = identify(host, path, query);

  if (source === 'LinkedIn' && externalId !== null) {
    return { normalized: `https://linkedin.com/jobs/view/${externalId}`, source, externalId };
  }

  const kept = query
    .filter(([key]) => !isTracking(key))
    .sort(([keyA, valueA], [keyB, valueB]) =>
      keyA === keyB ? compare(valueA, valueB) : compare(keyA, keyB),
    )
    .map(([key, value]) => (value.length === 0 ? key : `${key}=${value}`));

  const normalized = `https://${host}${path}${kept.length > 0 ? `?${kept.join('&')}` : ''}`;
  return { normalized, source, externalId };
}

/** Ordinal comparison (UTF-16 code units), as StringComparer.Ordinal in the API. */
const compare = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);
