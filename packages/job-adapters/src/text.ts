import { Readability } from '@mozilla/readability';

export const MAX_DESCRIPTION = 30_000;
const MAX_FIELD = 300;

/** Collapses whitespace and trims; undefined for empty text. */
export function clean(value: string | null | undefined, max = MAX_FIELD): string | undefined {
  const text = value?.replace(/\s+/g, ' ').trim();
  return text ? text.slice(0, max) : undefined;
}

/** Keeps paragraphs (block elements become line breaks), drops markup; never returns HTML. */
export function textOf(element: Node | null | undefined): string {
  if (!element) {
    return '';
  }

  const blocks = new Set([
    'P',
    'DIV',
    'LI',
    'UL',
    'OL',
    'BR',
    'H1',
    'H2',
    'H3',
    'H4',
    'H5',
    'H6',
    'SECTION',
    'TR',
  ]);
  const parts: string[] = [];
  const walk = (node: Node) => {
    if (node.nodeType === 3) {
      parts.push(node.textContent ?? '');
      return;
    }

    // A document fragment (template content): its children.
    if (node.nodeType === 11) {
      node.childNodes.forEach(walk);
      return;
    }

    if (node.nodeType !== 1) {
      return;
    }

    const tag = (node as Element).tagName;
    if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'NOSCRIPT' || tag === 'TEMPLATE') {
      return;
    }

    if (tag === 'LI') {
      parts.push('\n- ');
    } else if (blocks.has(tag)) {
      parts.push('\n');
    }

    node.childNodes.forEach(walk);
    if (blocks.has(tag)) {
      parts.push('\n');
    }
  };
  walk(element);
  return normalizeText(parts.join(''));
}

/** Text from an HTML string (JSON-LD descriptions are HTML), parsed without running or loading anything. */
export function htmlToText(html: string, doc: Document): string {
  // The template's content belongs to an inert document: nothing in it loads or runs (images, event
  // handlers). It is read where it is and never moved into the page's document.
  const template = doc.createElement('template');
  template.innerHTML = html;
  return textOf(template.content);
}

export function normalizeText(text: string): string {
  return (
    text
      // Runs of spaces, tabs or no-break spaces (\s covers U+00A0); line breaks stay.
      .replace(/[^\S\n]+/g, ' ')
      .replace(/ *\n */g, '\n')
      // One line break between blocks (paragraphs and list items alike).
      .replace(/\n{2,}/g, '\n')
      .trim()
      .slice(0, MAX_DESCRIPTION)
  );
}

/** Generic fallback: the main text of the page (or of one container) by Mozilla Readability. */
export function readableText(doc: Document, container?: Element | null): string {
  const source = doc.implementation.createHTMLDocument('offer');
  source.body.appendChild(source.importNode(container ?? doc.body, true));
  const article = new Readability(source, { charThreshold: 200 }).parse();
  return normalizeText(article?.textContent ?? textOf(container ?? doc.body));
}

/** The first element whose own text (ignoring case and surrounding whitespace) is one of the labels. */
export function findByText(root: ParentNode, selector: string, labels: string[]): Element | null {
  const wanted = labels.map((label) => label.toLowerCase());
  for (const element of root.querySelectorAll(selector)) {
    if (wanted.includes(element.textContent.trim().toLowerCase())) {
      return element;
    }
  }

  return null;
}
