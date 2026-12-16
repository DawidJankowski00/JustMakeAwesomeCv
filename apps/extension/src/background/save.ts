import { browser } from 'wxt/browser';
import {
  STAGES,
  type OfferRequest,
  type QueueItem,
  type QueueState,
  type RecentOffer,
  type SavedOffer,
  type SaveResult,
  type StageId,
  type TabMessage,
} from '../shared/messages';
import { read, remove, update } from '../shared/store';
import { api, toProblem, withSession } from './api';
import { track } from './busy';
import { rememberStatus } from './duplicates';
import { toSaved } from './offers';

const QUEUE = 'queue';
const RECENT = 'recent';
const RECENT_LIMIT = 10;
export const FLUSH_ALARM = 'flush-queue';

type Attempt = SaveResult | { kind: 'retry' };

/**
 * Saves the offer with `POST /api/v1/offers`. The idempotency key makes retries safe: when the API
 * cannot be reached (offline, sleeping server, rate limit) the offer is queued under the same key and
 * sent again later, so it is never saved twice.
 */
export async function saveOffer(
  offer: OfferRequest,
  idempotencyKey: string,
  tabId: number | null,
): Promise<SaveResult> {
  const result = await attempt(offer, idempotencyKey, tabId);
  if (result.kind !== 'retry') {
    return result;
  }

  await updateQueue((items) =>
    items.some((item) => item.key === idempotencyKey)
      ? items
      : [
          ...items,
          {
            key: idempotencyKey,
            offer,
            queuedAt: new Date().toISOString(),
            attempts: 1,
            ...(tabId === null ? {} : { tabId }),
          },
        ],
  );
  return { kind: 'queued' };
}

async function attempt(offer: OfferRequest, key: string, tabId: number | null): Promise<Attempt> {
  let result;
  try {
    result = await withSession(() =>
      api.POST('/api/v1/offers', {
        body: { ...offer, source: 'Extension' },
        headers: { 'Idempotency-Key': key },
      }),
    );
  } catch {
    return { kind: 'retry' };
  }

  if (result === 'signedOut') {
    return { kind: 'signedOut' };
  }

  const { response, data, error } = result;
  if (response.ok && data) {
    const saved = toSaved(data);
    await onSaved(offer.url, saved, tabId);
    return { kind: 'saved', offer: saved };
  }

  const problem = toProblem(error);
  if (response.status === 409 && problem.code === 'offer_duplicate') {
    const existing = existingOffer(problem as Record<string, unknown>, offer);
    await rememberStatus(offer.url, existing);
    await notifyTab(tabId);
    return { kind: 'duplicate', offer: existing };
  }

  if (response.status === 400) {
    return { kind: 'invalid', errors: problem.errors ?? {} };
  }

  if (response.status === 408 || response.status === 429 || response.status >= 500) {
    return { kind: 'retry' };
  }

  return { kind: 'error', code: problem.code ?? `http_${String(response.status)}` };
}

/** The saved offer named by a duplicate error (`existingOfferId`, `stage`). */
function existingOffer(problem: Record<string, unknown>, offer: OfferRequest): SavedOffer | null {
  const id = problem.existingOfferId;
  const stage = problem.stage;
  return typeof id === 'string' && STAGES.includes(stage as StageId)
    ? { id, title: offer.title, company: offer.company, stage: stage as StageId, appliedAt: null }
    : null;
}

async function onSaved(url: string | null, offer: SavedOffer, tabId: number | null) {
  await rememberStatus(url, offer);
  await update<RecentOffer[]>('local', RECENT, (recent = []) =>
    [
      { ...offer, savedAt: new Date().toISOString() },
      ...recent.filter((item) => item.id !== offer.id),
    ].slice(0, RECENT_LIMIT),
  );
  await notifyTab(tabId);
}

/** Asks the page's button to show the new state (the tab may be gone or show another page). */
async function notifyTab(tabId: number | null | undefined) {
  if (tabId === null || tabId === undefined) {
    return;
  }

  try {
    await browser.tabs.sendMessage(tabId, { type: 'refresh' } satisfies TabMessage);
  } catch {
    // No content script there any more.
  }
}

export const recentOffers = async () => (await read<RecentOffer[]>('local', RECENT)) ?? [];

// ---- Offline queue -------------------------------------------------------------------------------

/** Changes the queue one change at a time (saves and flushes interleave in the service worker). */
async function updateQueue(change: (items: QueueItem[]) => QueueItem[]): Promise<QueueItem[]> {
  const items =
    (await update<QueueItem[]>('local', QUEUE, (current = []) => change(current))) ?? [];
  await showQueue(items);
  return items;
}

const pendingOf = (items: QueueItem[]) => items.filter((item) => item.error === undefined);

/** Badge with the number of waiting offers; the alarm retries while any are waiting. */
async function showQueue(items: QueueItem[]) {
  const pending = pendingOf(items).length;
  await browser.action.setBadgeText({ text: pending > 0 ? String(pending) : '' });
  await browser.action.setBadgeBackgroundColor({ color: '#b45309' });
  if (pending > 0) {
    await browser.alarms.create(FLUSH_ALARM, { periodInMinutes: 1 });
  } else {
    await browser.alarms.clear(FLUSH_ALARM);
  }
}

export async function queueState(): Promise<QueueState> {
  const items = (await read<QueueItem[]>('local', QUEUE)) ?? [];
  return {
    pending: pendingOf(items).length,
    failed: items.flatMap((item) =>
      item.error === undefined
        ? []
        : [
            {
              key: item.key,
              title: item.offer.title,
              company: item.offer.company,
              error: item.error,
            },
          ],
    ),
  };
}

let flushing: Promise<QueueState> | null = null;

/** Sends the waiting offers in order; stops at the first one the API cannot take yet. */
export function flushQueue(): Promise<QueueState> {
  flushing ??= track(runFlush()).finally(() => {
    flushing = null;
  });
  return flushing;
}

async function runFlush(): Promise<QueueState> {
  const tried = new Set<string>();
  for (;;) {
    // The queue as it is now: items discarded meanwhile are not sent, items added meanwhile are.
    const item = pendingOf((await read<QueueItem[]>('local', QUEUE)) ?? []).find(
      (candidate) => !tried.has(candidate.key),
    );
    if (!item) {
      break;
    }

    tried.add(item.key);
    const result = await attempt(item.offer, item.key, item.tabId ?? null);
    if (result.kind === 'signedOut') {
      // Nothing can be sent until the user signs in (which flushes again): stop the retries.
      await browser.alarms.clear(FLUSH_ALARM);
      break;
    }

    if (result.kind === 'retry') {
      await updateQueue((items) =>
        items.map((other) =>
          other.key === item.key ? { ...other, attempts: other.attempts + 1 } : other,
        ),
      );
      break;
    }

    if (result.kind === 'saved' || result.kind === 'duplicate') {
      await updateQueue((items) => items.filter((other) => other.key !== item.key));
    } else {
      const error =
        result.kind === 'invalid'
          ? 'validation_failed'
          : result.kind === 'error'
            ? result.code
            : 'error';
      await updateQueue((items) =>
        items.map((other) => (other.key === item.key ? { ...other, error } : other)),
      );
    }
  }

  return queueState();
}

export async function discardQueued(key: string): Promise<QueueState> {
  await updateQueue((items) => items.filter((item) => item.key !== key));
  return queueState();
}

/**
 * Forgets what belongs to the signed-in user: waiting offers (never sent under another account) and
 * the recently saved list.
 */
export async function clearUserData(): Promise<void> {
  await updateQueue(() => []);
  await remove('local', RECENT);
}

/** Restores the badge and the alarm (after the browser starts or the extension updates). */
export async function restoreQueue(): Promise<void> {
  await showQueue((await read<QueueItem[]>('local', QUEUE)) ?? []);
}
