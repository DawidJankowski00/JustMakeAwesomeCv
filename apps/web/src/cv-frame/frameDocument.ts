import frameCss from './frame.css?inline';

/**
 * HTML of the isolated CV document used by the preview iframe. The styles are inlined (fonts are served
 * from the app's own origin), and the document contains no scripts: the parent page renders into it.
 */
export function frameDocument(lang: string): string {
  return `<!doctype html><html lang="${lang === 'pl' ? 'pl' : 'en'}"><head><meta charset="utf-8"><style>${frameCss}</style></head><body class="frame"><div id="cv" class="sheets"></div></body></html>`;
}
