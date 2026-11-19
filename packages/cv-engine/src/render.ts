import { paginate } from './legacy/paginate.js';
import { createTemplates, type CvTemplate } from './legacy/templates.js';
import {
  ACCENTS,
  FIT_STEPS,
  isAccent,
  isFont,
  sanitizePhoto,
  type CvState,
  type Translate,
} from './model';

export type { CvTemplate };

export const DEFAULT_TEMPLATE = 'awesome';

/** Template ids and metadata in the order of the style picker. */
export function listTemplates(t: Translate): { id: string; template: CvTemplate }[] {
  return Object.entries(createTemplates(t).templates).map(([id, template]) => ({ id, template }));
}

const escapeText = (value: string) => value.replace(/&/g, '&amp;').replace(/</g, '&lt;');

/**
 * Renders the whole CV as one long "master" element in `doc` (not yet paginated): template body, the
 * additional-information section and the consent line, with the accent colour and font of the settings.
 */
export function renderMaster(doc: Document, data: CvState, t: Translate): HTMLElement {
  const { templates, parts } = createTemplates(t);
  const templateId = Object.hasOwn(templates, data.settings.template)
    ? data.settings.template
    : DEFAULT_TEMPLATE;
  const template = templates[templateId];
  if (!template) {
    throw new Error(`Template ${templateId} is not available.`);
  }

  const safe: CvState = {
    ...data,
    personal: { ...data.personal, photo: sanitizePhoto(data.personal.photo) },
  };

  const master = doc.createElement('div');
  // Settings may also come from URL parameters (render.html): only known values reach the CSS.
  const font = isFont(data.settings.font) ? data.settings.font : 'inter';
  master.className = `cv tpl-${templateId} font-${font}`;
  master.style.setProperty(
    '--accent',
    isAccent(data.settings.accent) ? data.settings.accent : ACCENTS[0],
  );
  master.innerHTML = template.render(safe);

  const host = master.querySelector('.main, .body') ?? master;
  host.insertAdjacentHTML('beforeend', parts.additional(safe, templateId));
  if (safe.consent.trim()) {
    host.insertAdjacentHTML('beforeend', `<p class="consent">${escapeText(safe.consent)}</p>`);
  }

  return master;
}

export interface Layout {
  pages: HTMLElement[];
  /** 1 = natural size; below 1 the content was shrunk to fit the target page count. */
  scale: number;
  /** The target page count could not be reached even at the smallest scale. */
  failed: boolean;
}

/**
 * Lays the master out on A4 pages. With `target` > 0 the content is shrunk step by step until it fits
 * that many pages. The master must be attached to a document with the template styles loaded.
 */
export function layoutPages(
  master: HTMLElement,
  target: number,
  breaks: CvState['settings']['breaks'],
): Layout {
  let scale = 1;
  let result = paginate(master, { scale, breaks });
  let failed = false;
  if (target && result.pages.length > target) {
    failed = true;
    for (const step of FIT_STEPS) {
      scale = step;
      result = paginate(master, { scale, breaks });
      if (result.pages.length <= target) {
        failed = false;
        break;
      }
    }
  }

  return { pages: result.pages, scale, failed };
}

/** Puts the pages into `container` as A4 sheets; a shrunk layout is scaled back to A4 with a transform. */
export function mountPages(container: HTMLElement, layout: Layout): number {
  const doc = container.ownerDocument;
  container.className = 'sheets';
  container.style.transform = '';
  container.replaceChildren(
    ...layout.pages.map((page) => {
      const sheet = doc.createElement('div');
      sheet.className = 'sheet';
      if (layout.scale < 1) {
        page.style.transform = `scale(${String(layout.scale)})`;
        page.style.transformOrigin = '0 0';
      }

      sheet.appendChild(page);
      return sheet;
    }),
  );
  return layout.pages.length;
}

/** Renders, paginates and mounts a CV into `container`; returns the layout summary. */
export function renderCv(
  container: HTMLElement,
  data: CvState,
  t: Translate,
  target = 0,
): Omit<Layout, 'pages'> & { count: number } {
  const master = renderMaster(container.ownerDocument, data, t);
  const layout = layoutPages(master, target, data.settings.breaks);
  const count = mountPages(container, layout);
  return { count, scale: layout.scale, failed: layout.failed };
}
