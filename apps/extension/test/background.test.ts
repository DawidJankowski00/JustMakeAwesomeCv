// @vitest-environment node
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { browser } from 'wxt/browser';
import { fakeBrowser } from 'wxt/testing/fake-browser';
import { accountState, signIn } from '../src/background/auth';
import { DUPLICATE_TTL_MS, offerStatus } from '../src/background/duplicates';
import { handleMessage } from '../src/background/handler';
import {
  discardQueued,
  FLUSH_ALARM,
  flushQueue,
  queueState,
  recentOffers,
  saveOffer,
} from '../src/background/save';
import type { Draft, OfferRequest, QueueItem } from '../src/shared/messages';
import { read, update } from '../src/shared/store';
import { useFakeApi } from './fakeApi';

const OFFER_URL = 'https://justjoin.it/job-offer/acme-senior-dotnet-developer-warszawa';

const request = (overrides: Partial<OfferRequest> = {}): OfferRequest => ({
  url: OFFER_URL,
  title: 'Senior .NET Developer',
  company: 'Acme',
  location: 'Warszawa',
  workMode: 'Hybrid',
  salaryMin: 20000,
  salaryMax: 28000,
  salaryCurrency: 'PLN',
  salaryPeriod: 'Month',
  salaryIsGross: false,
  descriptionText: 'About the role',
  applyUrl: null,
  cvLanguage: 'en',
  notes: null,
  stage: 'Saved',
  ...overrides,
});

const key = () => crypto.randomUUID();
const badge = () => browser.action.getBadgeText({});
const page = (url = 'chrome-extension://test-extension-id/popup.html'): Sender => ({
  id: browser.runtime.id,
  url,
});
type Sender = Parameters<typeof handleMessage>[1];
const sender = (tabId: number) =>
  ({ id: browser.runtime.id, url: OFFER_URL, tab: { id: tabId } }) as Sender;
const contentScript = sender(7);

describe('service worker', () => {
  let api: ReturnType<typeof useFakeApi>;

  beforeEach(() => {
    api = useFakeApi();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  /** Runs the background entrypoint (listeners of the APIs the fake browser lacks are stubbed). */
  const startServiceWorker = async () => {
    const listeners = { menu: vi.fn(), command: vi.fn() };
    fakeBrowser.contextMenus.onClicked.addListener = listeners.menu;
    fakeBrowser.commands.onCommand.addListener = listeners.command;
    vi.stubGlobal('self', new EventTarget());
    const { default: background } = await import('../src/entrypoints/background');
    background.main();
    await flushQueue();
    return listeners;
  };

  const signedIn = async () => {
    const result = await signIn({ email: 'Ada@Example.com', name: 'Ada' });
    expect(result).toEqual({ ok: true, user: { email: 'ada@example.com', name: 'Ada' } });
  };

  describe('offer status (duplicate check)', () => {
    it('reports signed-out without calling the API', async () => {
      expect(await offerStatus(OFFER_URL)).toEqual({ kind: 'signedOut' });
      expect(api.state.requests).toHaveLength(0);
    });

    it('checks the normalized URL once and caches the answer for ten minutes', async () => {
      vi.useFakeTimers({ toFake: ['Date'] });
      await signedIn();

      expect(await offerStatus(`${OFFER_URL}?utm_source=newsletter`)).toEqual({ kind: 'new' });
      expect(await offerStatus(OFFER_URL)).toEqual({ kind: 'new' });
      const checks = api.requests('GET', '/api/v1/offers/duplicates');
      expect(checks).toHaveLength(1);
      expect(checks[0]?.search.get('url')).toBe(OFFER_URL);

      vi.setSystemTime(Date.now() + DUPLICATE_TTL_MS + 1);
      await offerStatus(OFFER_URL);
      expect(api.requests('GET', '/api/v1/offers/duplicates')).toHaveLength(2);
    });

    it('recognizes a LinkedIn job opened from search by its canonical URL', async () => {
      await signedIn();
      await saveOffer(
        request({ url: 'https://www.linkedin.com/jobs/view/3912345678/' }),
        key(),
        null,
      );

      const status = await offerStatus(
        'https://www.linkedin.com/jobs/search/?currentJobId=3912345678&keywords=dotnet',
      );

      expect(status).toMatchObject({ kind: 'saved', offer: { title: 'Senior .NET Developer' } });
    });

    it('reports a saved offer with its stage', async () => {
      await signedIn();
      await saveOffer(request({ stage: 'Applied' }), key(), null);
      await browser.storage.session.remove('duplicates');

      const status = await offerStatus(OFFER_URL);

      expect(status).toMatchObject({ kind: 'saved', offer: { stage: 'Applied', company: 'Acme' } });
      expect(api.requests('GET', '/api/v1/offers/duplicates')).toHaveLength(1);
    });

    it('reports an unknown state when the API cannot be reached', async () => {
      await signedIn();
      const { http, HttpResponse } = await import('msw');
      const { server } = await import('./server');
      server.use(http.get('*/api/v1/offers/duplicates', () => HttpResponse.error()));

      expect(await offerStatus(OFFER_URL)).toEqual({ kind: 'unknown' });
    });
  });

  describe('saving', () => {
    it('creates the offer as saved from the extension, with an idempotency key', async () => {
      await signedIn();
      const idempotencyKey = key();

      const result = await saveOffer(request(), idempotencyKey, null);

      expect(result).toMatchObject({ kind: 'saved', offer: { title: 'Senior .NET Developer' } });
      const [post] = api.requests('POST', '/api/v1/offers');
      expect(post?.headers.get('Idempotency-Key')).toBe(idempotencyKey);
      expect(post?.body).toMatchObject({ source: 'Extension', url: OFFER_URL, stage: 'Saved' });
      expect(await recentOffers()).toMatchObject([{ title: 'Senior .NET Developer' }]);
      // The button shows the new state without another request.
      expect(await offerStatus(OFFER_URL)).toMatchObject({ kind: 'saved' });
      expect(api.requests('GET', '/api/v1/offers/duplicates')).toHaveLength(0);
    });

    it('tells the page button to refresh after saving', async () => {
      await signedIn();
      const sendMessage = vi.spyOn(browser.tabs, 'sendMessage').mockResolvedValue(undefined);

      await saveOffer(request(), key(), 7);

      expect(sendMessage).toHaveBeenCalledWith(7, { type: 'refresh' });
    });

    it('reports an offer that is already saved', async () => {
      await signedIn();
      const first = await saveOffer(request(), key(), null);

      const second = await saveOffer(request({ title: 'Other title' }), key(), null);

      expect(first.kind).toBe('saved');
      expect(second).toEqual({
        kind: 'duplicate',
        offer: {
          id: first.kind === 'saved' ? first.offer.id : '',
          title: 'Other title',
          company: 'Acme',
          stage: 'Saved',
          appliedAt: null,
        },
      });
    });

    it('returns the validation errors of the API', async () => {
      await signedIn();

      const result = await saveOffer(request({ title: ' ' }), key(), null);

      expect(result).toEqual({
        kind: 'invalid',
        errors: { Title: ["'Title' must not be empty."] },
      });
      expect(await queueState()).toEqual({ pending: 0, failed: [] });
    });

    it('asks to sign in again when the API no longer accepts the token', async () => {
      await signedIn();
      api.revokeTokens();

      expect(await saveOffer(request(), key(), null)).toEqual({ kind: 'signedOut' });
      expect(await accountState()).toEqual({
        mode: 'development',
        user: null,
        lastEmail: 'ada@example.com',
      });
    });
  });

  describe('offline queue', () => {
    it('queues an offer the API cannot take and sends it later under the same key', async () => {
      await signedIn();
      api.state.failures.push('network');
      const idempotencyKey = key();

      expect(await saveOffer(request(), idempotencyKey, null)).toEqual({ kind: 'queued' });
      expect(await badge()).toBe('1');
      expect(await browser.alarms.get(FLUSH_ALARM)).toBeDefined();

      expect(await flushQueue()).toEqual({ pending: 0, failed: [] });

      const posts = api.requests('POST', '/api/v1/offers');
      expect(posts.map((post) => post.headers.get('Idempotency-Key'))).toEqual([
        idempotencyKey,
        idempotencyKey,
      ]);
      expect(api.state.offers).toHaveLength(1);
      expect(await badge()).toBe('');
      expect(await browser.alarms.get(FLUSH_ALARM)).toBeUndefined();
    });

    it('never saves twice when a sent offer is retried (lost response)', async () => {
      await signedIn();
      const idempotencyKey = key();
      await saveOffer(request(), idempotencyKey, null);

      // The same key again, e.g. a retry after the response was lost: the API replays the result.
      const again = await saveOffer(request(), idempotencyKey, null);

      expect(again.kind).toBe('saved');
      expect(api.state.offers).toHaveLength(1);
    });

    it('keeps waiting offers in order while the server is unavailable', async () => {
      await signedIn();
      api.state.failures.push(503, 503);
      await saveOffer(request(), key(), null);
      await saveOffer(
        request({ url: 'https://theprotocol.it/szczegoly/praca/x,oferta,abc', title: 'Second' }),
        key(),
        null,
      );
      expect(await badge()).toBe('2');

      api.state.failures.push(503);
      expect(await flushQueue()).toEqual({ pending: 2, failed: [] });
      // The second offer is not tried while the first one fails.
      expect(api.requests('POST', '/api/v1/offers')).toHaveLength(3);

      expect(await flushQueue()).toEqual({ pending: 0, failed: [] });
      expect(api.state.offers.map((offer) => offer.title)).toEqual([
        'Senior .NET Developer',
        'Second',
      ]);
    });

    it('sends the queue when the alarm fires', async () => {
      await signedIn();
      await startServiceWorker();
      api.state.failures.push('network');
      await saveOffer(request(), key(), null);
      expect(await queueState()).toEqual({ pending: 1, failed: [] });

      await fakeBrowser.alarms.onAlarm.trigger({
        name: FLUSH_ALARM,
        scheduledTime: Date.now(),
        persistAcrossSessions: true,
      });

      await vi.waitFor(async () => {
        expect(await queueState()).toEqual({ pending: 0, failed: [] });
      });
      expect(api.state.offers).toHaveLength(1);
    });

    it('sends the queue when the service worker starts', async () => {
      await signedIn();
      api.state.failures.push('network');
      await saveOffer(request(), key(), null);

      await startServiceWorker();

      await vi.waitFor(async () => {
        expect(await queueState()).toEqual({ pending: 0, failed: [] });
      });
    });

    it('stops retrying while signed out, without losing or skipping offers', async () => {
      await signedIn();
      api.state.failures.push('network', 'network');
      await saveOffer(request(), key(), null);
      await saveOffer(request({ url: null, title: 'Second' }), key(), null);
      api.revokeTokens();
      const posts = api.requests('POST', '/api/v1/offers').length;

      expect(await flushQueue()).toEqual({ pending: 2, failed: [] });

      // One attempt (401), nothing after it, and no alarm waking the worker every minute.
      expect(api.requests('POST', '/api/v1/offers')).toHaveLength(posts + 1);
      expect(await browser.alarms.get(FLUSH_ALARM)).toBeUndefined();
      expect(await badge()).toBe('2');
    });

    it('does not send an offer discarded while the queue is being sent', async () => {
      await signedIn();
      api.state.failures.push('network', 'network');
      await saveOffer(request(), key(), null);
      await saveOffer(request({ url: null, title: 'Discarded' }), key(), null);
      const discarded = (await read<{ key: string }[]>('local', 'queue'))?.[1]?.key ?? '';
      let release: () => void = () => undefined;
      api.state.hold = new Promise((resolve) => {
        release = resolve;
      });

      const flushed = flushQueue();
      await vi.waitFor(() => {
        expect(api.requests('POST', '/api/v1/offers')).toHaveLength(3);
      });
      await discardQueued(discarded);
      api.state.hold = null;
      release();

      expect(await flushed).toEqual({ pending: 0, failed: [] });
      expect(api.state.offers.map((offer) => offer.title)).toEqual(['Senior .NET Developer']);
    });

    it('sends an offer queued while the queue is being sent in the same run', async () => {
      await signedIn();
      api.state.failures.push('network');
      await saveOffer(request(), key(), null);
      let release: () => void = () => undefined;
      api.state.hold = new Promise((resolve) => {
        release = resolve;
      });

      const flushed = flushQueue();
      await vi.waitFor(() => {
        expect(api.requests('POST', '/api/v1/offers')).toHaveLength(2);
      });
      // Queued meanwhile (e.g. another tab saved while offline).
      await update<QueueItem[]>('local', 'queue', (items = []) => [
        ...items,
        { key: key(), offer: request({ url: null, title: 'Late' }), queuedAt: '', attempts: 1 },
      ]);
      api.state.hold = null;
      release();

      expect(await flushed).toEqual({ pending: 0, failed: [] });
      expect(api.state.offers.map((offer) => offer.title).sort()).toEqual([
        'Late',
        'Senior .NET Developer',
      ]);
    });

    it('sets aside an offer whose key the API already used for other values', async () => {
      await signedIn();
      const reused = key();
      await saveOffer(request(), reused, null);
      api.state.failures.push('network');
      await saveOffer(request({ title: 'Changed later' }), reused, null);

      const state = await flushQueue();

      expect(state.pending).toBe(0);
      expect(state.failed).toMatchObject([
        { title: 'Changed later', error: 'idempotency_key_reused' },
      ]);
    });

    it('keeps both offers in the recent list when two tabs save at once', async () => {
      await signedIn();

      await Promise.all([
        saveOffer(request(), key(), 1),
        saveOffer(request({ url: null, title: 'Other tab' }), key(), 2),
      ]);

      expect((await recentOffers()).map((offer) => offer.title).sort()).toEqual([
        'Other tab',
        'Senior .NET Developer',
      ]);
    });

    it('sets aside an offer the API rejects, until the user discards it', async () => {
      await signedIn();
      api.state.failures.push('network');
      await saveOffer(request({ title: ' ' }), key(), null);

      const state = await flushQueue();

      expect(state).toEqual({
        pending: 0,
        failed: [
          {
            key: expect.any(String) as string,
            title: ' ',
            company: 'Acme',
            error: 'validation_failed',
          },
        ],
      });
      expect(await badge()).toBe('');
      expect(await discardQueued(state.failed[0]?.key ?? '')).toEqual({ pending: 0, failed: [] });
    });
  });

  describe('messages', () => {
    beforeEach(() => {
      fakeBrowser.sidePanel.setOptions = vi.fn(() => Promise.resolve());
      fakeBrowser.sidePanel.open = vi.fn(() => Promise.resolve());
    });

    it('ignores messages of other extensions', () => {
      expect(
        handleMessage({ type: 'account' }, { id: 'other', url: 'chrome-extension://other/' }),
      ).toBeUndefined();
    });

    it('lets content scripts only ask for a status and open the form', async () => {
      await signedIn();

      await expect(
        handleMessage({ type: 'status', url: OFFER_URL }, contentScript),
      ).resolves.toEqual({ kind: 'new' });
      for (const message of [
        { type: 'save', tabId: 7, idempotencyKey: key(), offer: request() },
        { type: 'signOut' },
        { type: 'account' },
        { type: 'flush' },
      ]) {
        await expect(handleMessage(message, contentScript)).rejects.toThrow('Not allowed.');
      }

      expect(api.requests('POST', '/api/v1/offers')).toHaveLength(0);
    });

    it('rejects malformed messages', async () => {
      await expect(
        handleMessage({ type: 'status', url: 'javascript:alert(1)' }, contentScript),
      ).rejects.toThrow('Invalid message.');
      await expect(handleMessage({ type: 'save', offer: {} }, page())).rejects.toThrow(
        'Invalid message.',
      );
    });

    it('opens the side panel of the tab with the offer read from the page', async () => {
      const result = await handleMessage(
        {
          type: 'open',
          url: `${OFFER_URL}?utm_source=x`,
          offer: {
            url: OFFER_URL,
            source: 'JustJoinIt',
            externalId: 'acme',
            title: 'x'.repeat(400),
            salary: [],
            skills: [{ name: 'C#' }],
            descriptionText: 'Text',
            confidence: { title: 0.95 },
          },
        },
        contentScript,
      );

      expect(result).toEqual({ opened: true });
      expect(fakeBrowser.sidePanel.setOptions).toHaveBeenCalledWith({
        tabId: 7,
        path: 'sidepanel.html?tab=7',
        enabled: true,
      });
      expect(fakeBrowser.sidePanel.open).toHaveBeenCalledWith({ tabId: 7 });
      const draft = await read<Draft>('session', 'draft.7');
      expect(draft?.url).toBe(OFFER_URL);
      // Page text is cut to the API's limits.
      expect(draft?.offer?.title).toHaveLength(300);

      await expect(handleMessage({ type: 'draft', tabId: 7 }, page())).resolves.toEqual(draft);
    });

    it('opens the form from the URL alone when the page could not be read', async () => {
      await handleMessage({ type: 'open', url: OFFER_URL, offer: null }, contentScript);

      expect(await read<Draft>('session', 'draft.7')).toMatchObject({
        url: OFFER_URL,
        offer: null,
      });
    });

    it('saves from the keyboard shortcut and the context menu like from the button', async () => {
      const { command, menu } = await startServiceWorker();
      const extracted = {
        url: OFFER_URL,
        offer: {
          url: OFFER_URL,
          source: 'JustJoinIt',
          externalId: null,
          title: 'From the shortcut',
          salary: [],
          skills: [],
          descriptionText: '',
          confidence: {},
        },
      };
      const sendMessage = vi
        .spyOn(browser.tabs, 'sendMessage')
        .mockResolvedValue(extracted as never);
      const onCommand = command.mock.calls[0]?.[0] as (name: string, tab: { id: number }) => void;
      const onMenu = menu.mock.calls[0]?.[0] as (
        info: { menuItemId: string },
        tab: { id: number },
      ) => void;

      onCommand('save-offer', { id: 3 });
      await vi.waitFor(async () => {
        expect(await read<Draft>('session', 'draft.3')).toMatchObject({
          offer: { title: 'From the shortcut' },
        });
      });
      expect(sendMessage).toHaveBeenCalledWith(3, { type: 'extract' });
      expect(fakeBrowser.sidePanel.open).toHaveBeenCalledWith({ tabId: 3 });

      onMenu({ menuItemId: 'save-offer' }, { id: 4 });
      await vi.waitFor(async () => {
        expect(await read<Draft>('session', 'draft.4')).toBeDefined();
      });
    });

    it('opens an empty panel from the shortcut on a page without the content script', async () => {
      const { command } = await startServiceWorker();
      await handleMessage({ type: 'open', url: OFFER_URL, offer: null }, sender(5));
      vi.spyOn(browser.tabs, 'sendMessage').mockRejectedValue(new Error('No receiving end.'));
      const onCommand = command.mock.calls[0]?.[0] as (name: string, tab: { id: number }) => void;

      onCommand('save-offer', { id: 5 });

      await vi.waitFor(async () => {
        // The old draft of the tab is not shown for a page that cannot be saved.
        expect(await read<Draft>('session', 'draft.5')).toBeUndefined();
      });
      expect(fakeBrowser.sidePanel.open).toHaveBeenCalledWith({ tabId: 5 });
    });
  });

  describe('accounts on a shared browser', () => {
    const signInAs = (email: string) => handleMessage({ type: 'signIn', email }, page());

    it('forgets everything of the user on sign-out', async () => {
      await signedIn();
      await offerStatus(OFFER_URL);
      await saveOffer(request(), key(), null);
      api.state.failures.push('network');
      await saveOffer(request({ url: null, title: 'Waiting' }), key(), null);
      await handleMessage({ type: 'open', url: OFFER_URL, offer: null }, contentScript);

      const state = await handleMessage({ type: 'signOut' }, page());

      expect(state).toEqual({ mode: 'development', user: null, lastEmail: null });
      expect(await queueState()).toEqual({ pending: 0, failed: [] });
      expect(await recentOffers()).toEqual([]);
      expect(await read('session', 'draft.7')).toBeUndefined();
      expect(await read('session', 'duplicates')).toBeUndefined();
      expect(await badge()).toBe('');
      expect(await browser.alarms.get(FLUSH_ALARM)).toBeUndefined();
      expect(await offerStatus(OFFER_URL)).toEqual({ kind: 'signedOut' });
    });

    it("never sends a previous user's waiting offers under another account", async () => {
      await signedIn();
      api.state.failures.push('network');
      await saveOffer(request(), key(), null);
      api.revokeTokens(); // Ada's session ended without a sign-out.

      await signInAs('bob@example.com');
      await flushQueue();

      expect(api.state.createdBy).toEqual([]);
      expect(await queueState()).toEqual({ pending: 0, failed: [] });
      expect(await recentOffers()).toEqual([]);
    });

    it('sends the waiting offers right after the same user signs in again', async () => {
      await signedIn();
      api.state.failures.push('network');
      await saveOffer(request(), key(), null);
      api.revokeTokens();

      await signInAs('ada@example.com');

      await vi.waitFor(() => {
        expect(api.state.createdBy).toEqual(['ada@example.com']);
      });
    });
  });
});
