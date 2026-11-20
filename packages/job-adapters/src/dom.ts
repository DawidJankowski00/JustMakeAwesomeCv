import { clean, findByText, readableText } from './text';
import type { Skill } from './types';

export const first = (root: ParentNode, selectors: string): Element | null =>
  root.querySelector(selectors);

export const textAt = (root: ParentNode, selectors: string): string | undefined =>
  clean(first(root, selectors)?.textContent);

/**
 * A copy of `element` without the given parts (e.g. blocks with people's names), for reading text.
 * The page itself is never changed.
 */
export function without(element: Element, selectors: string[]): Element {
  const copy = element.cloneNode(true) as Element;
  for (const selector of selectors) {
    copy.querySelectorAll(selector).forEach((node) => {
      node.remove();
    });
  }

  return copy;
}

/** Readability text of a container with the excluded parts removed. */
export function readableWithout(
  doc: Document,
  container: Element | null,
  excluded: string[],
): string {
  return readableText(doc, without(container ?? doc.body, excluded));
}

/**
 * Skills listed under a heading such as "Tech stack": each skill is a short heading or list item after it
 * (in the same section), optionally followed by a level ("advanced", "regular", …).
 */
export function skillsAfterHeading(doc: Document, labels: string[]): Skill[] {
  const heading = findByText(doc, 'h2, h3, h4', labels);
  const section = heading?.parentElement;
  if (!heading || !section) {
    return [];
  }

  const names = [...section.querySelectorAll('h4, h5, li')].filter(
    (element) => element !== heading && !element.querySelector('h4, h5, li'),
  );
  const skills: Skill[] = [];
  for (const element of names) {
    const name = clean(element.textContent, 80);
    if (!name || name.length > 60) {
      continue;
    }

    const holder = element.parentElement;
    const levelText = holder
      ? clean([...holder.querySelectorAll(':scope > span')].at(-1)?.textContent, 40)
      : undefined;
    skills.push(levelText && levelText !== name ? { name, level: levelText } : { name });
  }

  return skills;
}

/** Text around the title (the offer header), where portals show salary, work mode and location. */
export function headerText(title: Element | null, levels = 3): string {
  let node: Element | null = title;
  for (let i = 0; i < levels && node?.parentElement; i++) {
    node = node.parentElement;
  }

  // Text of each node separated by spaces: neighbouring labels ("Senior", "Hybrid") stay separate words.
  return words(node).slice(0, 3000);
}

/** Text of every node, separated by spaces. */
export function words(root: Node | null): string {
  if (!root) {
    return '';
  }

  const parts: string[] = [];
  const walk = (node: Node) => {
    if (node.nodeType === 3) {
      parts.push(node.textContent ?? '');
    } else if (node.nodeType === 1 && !['SCRIPT', 'STYLE'].includes((node as Element).tagName)) {
      node.childNodes.forEach(walk);
    }
  };
  walk(root);
  return parts.join(' ').replace(/\s+/g, ' ').trim();
}
