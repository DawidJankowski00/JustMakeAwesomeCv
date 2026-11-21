/**
 * Standalone CV page (render.html): renders a CV without any app UI. Used by the visual regression tests
 * (sample CVs from URL parameters) and by the server-side PDF renderer (a whole CV document):
 *
 *   /render.html?sample=pl&template=awesome[&font=inter][&accent=%23e0475b][&fit=1]
 *   /render.html?mode=document  then  await window.jmacRenderDocument(json)
 *
 * `body[data-ready]` is set once fonts are loaded and the pages are laid out; `body[data-pages]` holds
 * the page count. In document mode an invalid document sets `body[data-error]` instead.
 */
import {
  createTranslator,
  emptyState,
  fileBaseName,
  loadSample,
  parseCvDocument,
  renderCv,
  type CvState,
  type Language,
} from '@jmac/cv-engine';
import './frame.css';

declare global {
  interface Window {
    /** Renders a CV document (CVMaker JSON) and resolves with the page count. */
    jmacRenderDocument?: (json: string) => Promise<number>;
  }
}

async function show(state: CvState, lang: Language): Promise<number> {
  const { t } = createTranslator(lang);
  await document.fonts.ready;
  const container = document.getElementById('cv');
  if (!container) {
    return 0;
  }

  const result = renderCv(container, state, t, Number(state.settings.fit) || 0);
  document.documentElement.lang = lang;
  document.title = fileBaseName(state);
  document.body.dataset.pages = String(result.count);
  document.body.dataset.ready = 'true';
  return result.count;
}

function renderFromParameters(params: URLSearchParams): Promise<number> {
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

  return show(state, lang);
}

/** The same validation as an imported file: unknown settings fall back to defaults, the photo must be an image data URL. */
function renderDocument(json: string): Promise<number> {
  const parsed = parseCvDocument(json, 'en');
  if (!parsed.ok) {
    document.body.dataset.error = parsed.error;
    return Promise.reject(new Error(parsed.error));
  }

  return show(parsed.state, parsed.state.settings.lang);
}

const params = new URLSearchParams(window.location.search);
if (params.get('mode') === 'document') {
  window.jmacRenderDocument = renderDocument;
} else {
  void renderFromParameters(params);
}
