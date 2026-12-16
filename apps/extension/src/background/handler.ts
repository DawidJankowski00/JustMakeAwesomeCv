import { parseOfferUrl } from '@jmac/offer-url';
import { browser, type Browser } from 'wxt/browser';
import {
  CONTENT_MESSAGES,
  extractResultSchema,
  messageSchema,
  type Draft,
  type PageOffer,
  type Responses,
  type SignInResult,
  type TabMessage,
} from '../shared/messages';
import { read, remove, removePrefixed, write } from '../shared/store';
import { accountEmail, accountState, signIn, signOut } from './auth';
import { clearStatuses, offerStatus } from './duplicates';
import { acceptNewVersion, waitingVersion } from './newVersion';
import {
  clearUserData,
  discardQueued,
  flushQueue,
  queueState,
  recentOffers,
  saveOffer,
} from './save';

type Sender = Browser.runtime.MessageSender;

const draftKey = (tabId: number) => `draft.${String(tabId)}`;

/**
 * Opens the side panel of a tab. Both calls are made synchronously, inside the user gesture (click,
 * shortcut, menu) that led here; the panel then reads the tab's draft.
 */
export function openPanel(tabId: number): Promise<boolean> {
  const options = browser.sidePanel.setOptions({
    tabId,
    path: `sidepanel.html?tab=${String(tabId)}`,
    enabled: true,
  });
  const open = browser.sidePanel.open({ tabId });
  return Promise.all([options, open]).then(
    () => true,
    () => false,
  );
}

async function storeDraft(tabId: number, url: string, offer: PageOffer | null): Promise<void> {
  const draft: Draft = {
    url: parseOfferUrl(url)?.normalized ?? url,
    offer,
    capturedAt: new Date().toISOString(),
  };
  await write('session', draftKey(tabId), draft);
}

export const forgetDraft = (tabId: number) => remove('session', draftKey(tabId));

const isExtensionPage = (sender: Sender) =>
  sender.url?.startsWith(browser.runtime.getURL('/')) === true;

/**
 * Handles a message from the content script or an extension page; undefined when the message is not
 * for this extension. Content scripts run in untrusted pages, so they may only ask for an offer's
 * status and open the form; signing in, saving and the queue are for the extension's own pages.
 */
export function handleMessage(raw: unknown, sender: Sender): Promise<unknown> | undefined {
  if (sender.id !== browser.runtime.id) {
    return undefined;
  }

  const parsed = messageSchema.safeParse(raw);
  if (!parsed.success) {
    return Promise.reject(new Error('Invalid message.'));
  }

  const message = parsed.data;
  const fromPage = isExtensionPage(sender);
  const tabId = sender.tab?.id;
  if (!fromPage && (!CONTENT_MESSAGES.includes(message.type) || tabId === undefined)) {
    return Promise.reject(new Error('Not allowed.'));
  }

  const reply = <T extends keyof Responses>(_type: T, value: Promise<Responses[T]>) => value;

  switch (message.type) {
    case 'status':
      return reply('status', offerStatus(message.url));
    case 'open': {
      if (tabId === undefined) {
        return Promise.reject(new Error('Not allowed.'));
      }

      const opened = openPanel(tabId);
      return reply(
        'open',
        storeDraft(tabId, message.url, message.offer)
          .then(() => opened)
          .then((value) => ({ opened: value })),
      );
    }
    case 'draft':
      return reply(
        'draft',
        read<Draft>('session', draftKey(message.tabId)).then((d) => d ?? null),
      );
    case 'save':
      return reply('save', saveOffer(message.offer, message.idempotencyKey, message.tabId));
    case 'account':
      return reply('account', accountState());
    case 'signIn':
      return reply(
        'signIn',
        signInAs({
          ...(message.email ? { email: message.email } : {}),
          ...(message.name ? { name: message.name } : {}),
          ...(message.code ? { code: message.code } : {}),
          ...(message.port !== undefined ? { port: message.port } : {}),
        }),
      );
    case 'signOut':
      return reply('signOut', signOut({ forget: true }).then(clearSignedInData).then(accountState));
    case 'queue':
      return reply('queue', queueState());
    case 'flush':
      return reply('flush', flushQueue());
    case 'discard':
      return reply('discard', discardQueued(message.key));
    case 'recent':
      return reply('recent', recentOffers());
    case 'newVersion':
      return reply('newVersion', waitingVersion());
    case 'acceptNewVersion':
      return reply('acceptNewVersion', acceptNewVersion());
  }
}

/** Data of the signed-in user kept in the browser: drafts, checks, waiting and recent offers. */
async function clearSignedInData(): Promise<void> {
  await clearUserData();
  await clearStatuses();
  await removePrefixed('session', 'draft.');
}

/**
 * Signs in; another account than the one the stored data belongs to starts clean, so it never sends
 * or sees the previous user's offers. Waiting offers of the same user are sent right away.
 */
async function signInAs(input: {
  email?: string;
  name?: string;
  code?: string;
  port?: number;
}): Promise<SignInResult> {
  const previous = await accountEmail();
  await clearStatuses();
  const result = await signIn(input);
  if (result.ok) {
    if (previous !== null && previous !== result.user.email) {
      await clearSignedInData();
    }

    void flushQueue();
  }

  return result;
}

/**
 * Keyboard shortcut and context menu: the same as clicking the page's button. The panel opens first
 * (inside the gesture); the content script then reads the offer the user has open.
 */
export async function saveFromTab(tab: Browser.tabs.Tab | undefined): Promise<void> {
  const tabId = tab?.id;
  if (tabId === undefined) {
    return;
  }

  const opened = openPanel(tabId);
  try {
    const response: unknown = await browser.tabs.sendMessage(tabId, {
      type: 'extract',
    } satisfies TabMessage);
    const result = extractResultSchema.safeParse(response);
    if (result.success) {
      await storeDraft(tabId, result.data.url, result.data.offer);
    } else {
      await forgetDraft(tabId);
    }
  } catch {
    // Not a supported page (no content script): the panel explains how to save offers.
    await forgetDraft(tabId);
  }

  await opened;
}
