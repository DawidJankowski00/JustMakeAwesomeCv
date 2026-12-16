import { formatDate, stageKey, translator, type Language } from '../shared/i18n';
import type { OfferStatus } from '../shared/messages';

/** `outdated`: the extension was reloaded, so this page's copy can do nothing until a refresh. */
export type ButtonState = OfferStatus | { kind: 'loading' } | { kind: 'outdated' };

/** Styles of the button inside its shadow root (the page's styles do not reach it, and vice versa). */
export const buttonCss = `
:host { all: initial; }
.jmac { display: inline-flex; flex-direction: column; align-items: flex-start; gap: 6px; margin: 8px 0; font: 600 14px/1.3 system-ui, -apple-system, "Segoe UI", sans-serif; }
.jmac.floating { position: fixed; right: 16px; bottom: 16px; z-index: 2147483646; margin: 0; align-items: flex-end; }
button { all: unset; box-sizing: border-box; cursor: pointer; border-radius: 8px; padding: 8px 14px; color: #fff; background: #4338ca; box-shadow: 0 1px 3px rgb(0 0 0 / 0.25); }
button:hover { background: #3730a3; }
button:focus-visible { outline: 3px solid #f59e0b; outline-offset: 2px; }
button[aria-busy="true"] { cursor: progress; opacity: 0.85; }
button.saved { background: #047857; }
button.saved:hover { background: #065f46; }
button.sign-in { background: #334155; }
button.sign-in:hover { background: #1e293b; }
.hint { max-width: 320px; margin: 0; padding: 6px 10px; border-radius: 6px; background: #fffbeb; color: #78350f; font-weight: 500; font-size: 13px; }
`;

/** Label of the button for a state (plain text, set with textContent). */
export function buttonLabel(state: ButtonState, language: Language): string {
  const t = translator(language);
  switch (state.kind) {
    case 'signedOut':
      return t('button.signIn');
    case 'saved': {
      const stage = t(stageKey(state.offer.stage));
      const date = state.offer.appliedAt ? formatDate(language, state.offer.appliedAt) : '';
      return date ? t('button.saved', { stage, date }) : t('button.savedNoDate', { stage });
    }
    case 'outdated':
      return t('button.outdated');
    default:
      return t('button.save');
  }
}

/** Renders the button into `root` (replacing its content); page text never becomes markup. */
export function renderButton(
  root: HTMLElement,
  options: {
    state: ButtonState;
    language: Language;
    floating: boolean;
    hint: string | null;
    onClick: () => void;
  },
): void {
  const { state, language } = options;
  const wrapper = document.createElement('div');
  wrapper.className = options.floating ? 'jmac floating' : 'jmac';

  const button = document.createElement('button');
  button.type = 'button';
  button.textContent = buttonLabel(state, language);
  button.className = state.kind === 'saved' ? 'saved' : state.kind === 'signedOut' ? 'sign-in' : '';
  if (state.kind === 'loading') {
    button.setAttribute('aria-busy', 'true');
  }

  if (state.kind === 'saved') {
    button.title = translator(language)('button.openSaved');
  }

  button.addEventListener('click', (event) => {
    event.preventDefault();
    options.onClick();
  });
  wrapper.append(button);

  if (options.hint) {
    const hint = document.createElement('p');
    hint.className = 'hint';
    hint.setAttribute('role', 'status');
    hint.textContent = options.hint;
    wrapper.append(hint);
  }

  root.replaceChildren(wrapper);
}
