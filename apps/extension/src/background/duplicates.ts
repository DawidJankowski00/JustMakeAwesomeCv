import { parseOfferUrl } from '@jmac/offer-url';
import type { OfferStatus, SavedOffer } from '../shared/messages';
import { read, remove, write } from '../shared/store';
import { api, withSession } from './api';
import { toSaved } from './offers';

/** Duplicate checks per normalized URL, kept for 10 minutes in session storage. */
const KEY = 'duplicates';
export const DUPLICATE_TTL_MS = 10 * 60_000;

type Cache = Record<string, { at: number; offer: SavedOffer | null }>;

const statusOf = (offer: SavedOffer | null): OfferStatus =>
  offer ? { kind: 'saved', offer } : { kind: 'new' };

/** Whether the offer at `url` is already saved; LinkedIn variants share the canonical job URL. */
export async function offerStatus(url: string): Promise<OfferStatus> {
  const parsed = parseOfferUrl(url);
  if (!parsed) {
    return { kind: 'new' };
  }

  const cached = (await read<Cache>('session', KEY))?.[parsed.normalized];
  if (cached && Date.now() - cached.at < DUPLICATE_TTL_MS) {
    return statusOf(cached.offer);
  }

  try {
    const result = await withSession(() =>
      api.GET('/api/v1/offers/duplicates', { params: { query: { url: parsed.normalized } } }),
    );
    if (result === 'signedOut') {
      return { kind: 'signedOut' };
    }

    if (!result.response.ok || !result.data) {
      return { kind: 'unknown' };
    }

    const offer = result.data.exact ? toSaved(result.data.exact) : null;
    await rememberStatus(parsed.normalized, offer);
    return statusOf(offer);
  } catch {
    return { kind: 'unknown' };
  }
}

/** Records a known state (e.g. right after saving), so the page button updates without a request. */
export async function rememberStatus(url: string | null, offer: SavedOffer | null): Promise<void> {
  const normalized = parseOfferUrl(url)?.normalized;
  if (!normalized) {
    return;
  }

  const now = Date.now();
  const cache = Object.fromEntries(
    Object.entries((await read<Cache>('session', KEY)) ?? {}).filter(
      ([, entry]) => now - entry.at < DUPLICATE_TTL_MS,
    ),
  );
  cache[normalized] = { at: now, offer };
  await write('session', KEY, cache);
}

/** Forgets all checks (another user may sign in next). */
export const clearStatuses = () => remove('session', KEY);
