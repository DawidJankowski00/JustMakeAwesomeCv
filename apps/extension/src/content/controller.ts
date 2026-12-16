import { findAdapter, readOffer } from '@jmac/job-adapters';
import type { ContentScriptContext } from 'wxt/utils/content-script-context';
import {
  createShadowRootUi,
  type ShadowRootContentScriptUi,
} from 'wxt/utils/content-script-ui/shadow-root';
import { config } from '../shared/config';
import { translator, type Language } from '../shared/i18n';
import type { ExtractResult } from '../shared/messages';
import { send } from '../shared/send';
import { getSettings, watchSettings } from '../shared/settings';
import { buttonCss, renderButton, type ButtonState } from './button';

/**
 * What the user asked to save: the offer open in this tab, read from the page only now. When the page
 * cannot be read (a changed layout), the form opens with the URL alone.
 */
export function extractOffer(): ExtractResult {
  const url = new URL(window.location.href);
  try {
    return { url: url.href, offer: readOffer(document, url) };
  } catch {
    return { url: url.href, offer: null };
  }
}

/**
 * The "Save" button on an offer page. It appears only on offer pages of the supported portals, follows
 * SPA navigation (JustJoinIT, LinkedIn) and shows whether the offer is already saved. The offer itself
 * is read only when the user clicks.
 */
export function createOfferButton(ctx: ContentScriptContext) {
  let ui: ShadowRootContentScriptUi<HTMLElement> | null = null;
  let mountedUrl: string | null = null;
  let mountedAnchor: Element | null = null;
  let state: ButtonState = { kind: 'loading' };
  let hint: string | null = null;
  let language: Language = 'en';
  let generation = 0;

  void getSettings().then((settings) => {
    language = settings.language;
    render();
  });
  ctx.onInvalidated(
    watchSettings((settings) => {
      language = settings.language;
      render();
    }),
  );

  function render() {
    const root = ui?.mounted;
    if (root) {
      renderButton(root, { state, language, floating: mountedAnchor === null, hint, onClick });
    }
  }

  /**
   * The extension was reloaded (an app update): this copy can reach nothing any more, so instead of a
   * button that silently fails the page says that it needs a refresh.
   */
  function showOutdated() {
    if (!ui) {
      return;
    }

    unmount();
    const host = document.createElement('jmac-outdated');
    const shadow = host.attachShadow({ mode: 'open' });
    const style = document.createElement('style');
    style.textContent = buttonCss;
    const root = document.createElement('div');
    shadow.append(style, root);
    renderButton(root, {
      state: { kind: 'outdated' },
      language,
      floating: true,
      hint: translator(language)('button.outdatedHint'),
      onClick: () => {
        window.location.reload();
      },
    });
    document.body.append(host);
  }

  function onClick() {
    if (ctx.isInvalid) {
      // Noticed only now: the notice has taken the button's place.
      return;
    }

    if (state.kind === 'saved') {
      window.open(`${config.webUrl}/offers/${state.offer.id}`, '_blank', 'noopener');
      return;
    }

    hint = null;
    const blocked = () => {
      hint = translator(language)('button.panelBlocked');
      render();
    };
    send({ type: 'open', ...extractOffer() }).then(({ opened }) => {
      if (opened) {
        render();
      } else {
        blocked();
      }
    }, blocked);
  }

  /** Asks the service worker whether the offer is saved (only the page URL is sent). */
  async function refresh() {
    const current = ++generation;
    const url = window.location.href;
    let next: ButtonState;
    try {
      next = await send({ type: 'status', url });
    } catch {
      next = { kind: 'unknown' };
    }

    if (current === generation && url === mountedUrl) {
      state = next;
      render();
    }
  }

  function unmount() {
    ui?.remove();
    ui = null;
    mountedUrl = null;
    mountedAnchor = null;
  }

  /** Shows, moves or removes the button for the page as it is now. */
  async function update() {
    const url = new URL(window.location.href);
    const adapter = findAdapter(url);
    if (!adapter?.isOfferPage(document, url)) {
      unmount();
      return;
    }

    const anchor = adapter.buttonAnchor(document);
    if (ui?.shadowHost.isConnected && mountedUrl === url.href && mountedAnchor === anchor) {
      return;
    }

    const sameOffer = mountedUrl === url.href;
    unmount();
    mountedUrl = url.href;
    mountedAnchor = anchor;
    if (!sameOffer) {
      state = { kind: 'loading' };
      hint = null;
    }

    const created = await createShadowRootUi(ctx, {
      name: 'jmac-save-offer',
      position: 'inline',
      anchor: anchor ?? document.body,
      append: anchor ? 'after' : 'last',
      css: buttonCss,
      isolateEvents: true,
      onMount: (container) => container,
    });
    // The page changed again while the UI was being created.
    if (ui || mountedUrl !== url.href || mountedAnchor !== anchor) {
      return;
    }

    ui = created;
    ui.mount();
    render();
    if (!sameOffer || state.kind === 'loading') {
      await refresh();
    }
  }

  return { update, refresh, unmount, showOutdated };
}
