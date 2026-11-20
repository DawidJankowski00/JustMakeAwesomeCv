import { browser } from 'wxt/browser';
import { defineContentScript } from 'wxt/utils/define-content-script';
import { createOfferButton, extractOffer } from '../content/controller';
import type { TabMessage } from '../shared/messages';
import { portalMatches } from '../shared/portals';

/**
 * Runs `action` once the page has been quiet for `ms` (SPA re-rendering), but at least every `maxWait`
 * on pages that never stop changing.
 */
function debounce(action: () => void, ms: number, maxWait: number) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let first: number | undefined;
  return () => {
    const now = Date.now();
    first ??= now;
    clearTimeout(timer);
    timer = setTimeout(
      () => {
        first = undefined;
        action();
      },
      Math.max(0, Math.min(ms, first + maxWait - now)),
    );
  };
}

export default defineContentScript({
  matches: portalMatches,
  runAt: 'document_idle',
  main(ctx) {
    const button = createOfferButton(ctx);
    const update = debounce(() => void button.update(), 300, 1500);

    update();
    ctx.addEventListener(window, 'wxt:locationchange', update);
    const observer = new MutationObserver(update);
    observer.observe(document.body, { childList: true, subtree: true });
    ctx.onInvalidated(() => {
      observer.disconnect();
      button.unmount();
    });

    // From the service worker: read the offer (shortcut, context menu) or refresh the button.
    browser.runtime.onMessage.addListener((message: TabMessage, sender, sendResponse) => {
      if (sender.id !== browser.runtime.id) {
        return false;
      }

      if (message.type === 'extract') {
        sendResponse(extractOffer());
      } else {
        void button.refresh();
      }

      return false;
    });
  },
});
