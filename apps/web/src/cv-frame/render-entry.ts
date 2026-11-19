/**
 * Standalone CV page (render.html): renders a CV from URL parameters without any app UI. Used by the
 * visual regression tests and, later, by the server-side PDF renderer.
 *
 *   /render.html?sample=pl&template=awesome[&font=inter][&accent=%23e0475b][&fit=1]
 *
 * `body[data-ready]` is set once fonts are loaded and the pages are laid out.
 */
import {
  createTranslator,
  emptyState,
  fileBaseName,
  loadSample,
  renderCv,
  type Language,
} from '@jmac/cv-engine';
import './frame.css';

async function render(): Promise<void> {
  const params = new URLSearchParams(window.location.search);
  const lang: Language = params.get('sample') === 'pl' || params.get('lang') === 'pl' ? 'pl' : 'en';
  const { t } = createTranslator(lang);

  let state = emptyState(lang);
  state.settings.template = params.get('template') ?? state.settings.template;
  state.settings.font = params.get('font') ?? state.settings.font;
  state.settings.accent = params.get('accent') ?? state.settings.accent;
  state.settings.fit = Number(params.get('fit') ?? 0);
  state.settings.showExample = false;
  if (params.has('sample')) {
    state = loadSample(state, t);
  }

  await document.fonts.ready;
  const container = document.getElementById('cv');
  if (!container) {
    return;
  }

  const result = renderCv(container, state, t, Number(state.settings.fit) || 0);
  document.documentElement.lang = lang;
  document.title = fileBaseName(state);
  document.body.dataset.pages = String(result.count);
  document.body.dataset.ready = 'true';
}

void render();
