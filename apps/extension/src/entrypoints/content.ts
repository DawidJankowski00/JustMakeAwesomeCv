import { browser, type Browser } from 'wxt/browser';
import { defineContentScript } from 'wxt/utils/define-content-script';
import { createOfferButton, extractOffer } from '../content/controller';
import { debounce } from '../content/debounce';
import type { TabMessage } from '../shared/messages';
import { portalMatches } from '../shared/portals';

export default defineContentScript({
  matches: portalMatches,
  runAt: 'document_idle',
  main(ctx) {
    const button = createOfferButton(ctx);
    const update = debounce(
      () => {
        if (!ctx.isInvalid) {
          void button.update();
        }
      },
      300,
      1500,
    );

    // From the service worker: read the offer (shortcut, context menu) or refresh the button.
    const onMessage = (
      message: TabMessage,
      sender: Browser.runtime.MessageSender,
      sendResponse: (response: unknown) => void,
    ) => {
      if (sender.id !== browser.runtime.id) {
        return false;
      }

      if (message.type === 'extract') {
        sendResponse(extractOffer());
      } else {
        void button.refresh();
      }

      return false;
    };

    update.run();
    ctx.addEventListener(window, 'wxt:locationchange', update.run);
    const observer = new MutationObserver(update.run);
    observer.observe(document.body, { childList: true, subtree: true });
    browser.runtime.onMessage.addListener(onMessage);

    // The extension was updated or reloaded: this copy of the script stops for good.
    ctx.onInvalidated(() => {
      update.cancel();
      observer.disconnect();
      browser.runtime.onMessage.removeListener(onMessage);
      button.unmount();
    });
  },
});
