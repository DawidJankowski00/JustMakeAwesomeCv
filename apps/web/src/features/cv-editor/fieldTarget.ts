import type { CvState, ListItem, ListKey } from '@jmac/cv-engine';
import type { ChangeKind } from '../../shared/cvDiff';

const FLASH_CLASS = 'cv-field-flash';
const FLASH_MS = 2_200;

const LIST_KEYS = new Set<string>([
  'experience',
  'education',
  'projects',
  'certifications',
  'languages',
]);

/** Converts a `CvChange.path` (e.g. `['experience', '0', 'description']`) to the `data-cv-field` key. */
export function pathToFieldAttr(path: string[]): string {
  return path.join('.');
}

/**
 * Converts a `CvChange.path` (e.g. `['experience', '0', 'description']`) to the backend warning
 * place format (`'experience[0].description'`).
 */
export function pathToBackendPlace(path: string[]): string {
  if (path.length >= 2 && /^\d+$/.test(path[1] ?? '')) {
    const base = `${path[0] ?? ''}[${path[1] ?? ''}]`;
    return path.length > 2 ? `${base}.${path.slice(2).join('.')}` : base;
  }

  return path.join('.');
}

/** True when the change represents a removed list entry (whose index belongs to the `before` list). */
export function isRemovedListEntry(kind: ChangeKind, path: string[]): boolean {
  return (
    kind === 'removed' &&
    path.length === 2 &&
    LIST_KEYS.has(path[0] ?? '') &&
    /^\d+$/.test(path[1] ?? '')
  );
}

const norm = (value: unknown): string =>
  typeof value === 'string' ? value.trim().toLowerCase() : '';

function primaryKey(listKey: ListKey, item: Record<string, unknown>): string {
  switch (listKey) {
    case 'experience':
      return norm(item.company) || norm(item.role);
    case 'education':
      return norm(item.school) || norm(item.degree);
    case 'projects':
    case 'certifications':
    case 'languages':
      return norm(item.name);
  }
}

function fullKey(listKey: ListKey, item: Record<string, unknown>): string {
  switch (listKey) {
    case 'experience':
      return `${norm(item.company)}|${norm(item.role)}`;
    case 'education':
      return `${norm(item.school)}|${norm(item.degree)}`;
    case 'certifications':
      return `${norm(item.name)}|${norm(item.issuer)}`;
    case 'projects':
    case 'languages':
      return norm(item.name);
  }
}

/** When the entry began (or was issued): tells two jobs at the same company apart. */
const since = (item: Record<string, unknown>): string => norm(item.start) || norm(item.date);

/** Finds the entry of a version in the current list; -1 when it is no longer there. */
function findEntryIndex(
  listKey: ListKey,
  versionList: unknown[],
  oldIndex: number,
  target: Record<string, unknown>,
  currentItems: ListItem[],
): number {
  const targetJson = JSON.stringify(target);
  const exact = currentItems.findIndex((item) => JSON.stringify(item) === targetJson);
  if (exact >= 0) {
    return exact;
  }

  const others = versionList.filter(
    (entry, i): entry is Record<string, unknown> =>
      i !== oldIndex && typeof entry === 'object' && entry !== null,
  );
  const only = (matches: (item: ListItem) => boolean): number => {
    const found = currentItems.flatMap((item, i) => (matches(item) ? [i] : []));
    const item = found.length === 1 ? currentItems[found[0] ?? -1] : undefined;
    // An entry that is another one of the same version is not this one.
    const isOther =
      item !== undefined &&
      others.some(
        (other) =>
          fullKey(listKey, other) === fullKey(listKey, item) && since(other) === since(item),
      );
    return item === undefined || isOther ? -1 : (found[0] ?? -1);
  };

  const targetFull = fullKey(listKey, target);
  if (targetFull && targetFull !== '|') {
    const full = only((item) => fullKey(listKey, item) === targetFull);
    if (full >= 0) {
      return full;
    }
  }

  // A new job title at the same company is the same entry only when it also began at the same time:
  // the company alone can be another job, added after this one was removed.
  const targetPrimary = primaryKey(listKey, target);
  const targetSince = since(target);
  return targetPrimary && targetSince
    ? only((item) => primaryKey(listKey, item) === targetPrimary && since(item) === targetSince)
    : -1;
}

/**
 * Resolves a change's `path` (from `versionContent`, or from the live CV when `versionContent` is
 * omitted) to its current position in `currentCv`. Returns `null` when no form field can be
 * targeted safely (e.g. removed list entry, `settings.*`, or a list entry no longer in the CV).
 */
export function resolveCurrentPath(
  kind: ChangeKind,
  path: string[],
  versionContent: Record<string, unknown> | undefined,
  currentCv: CvState,
): string[] | null {
  if (path.length === 0 || isRemovedListEntry(kind, path)) {
    return null;
  }

  const top = path[0] ?? '';
  // Style/Layout settings cards do not have data-cv-field targets; render as plain text.
  if (top === 'settings') {
    return null;
  }

  if (LIST_KEYS.has(top) && path.length >= 2 && /^\d+$/.test(path[1] ?? '')) {
    const listKey = top as ListKey;
    const oldIndex = Number(path[1]);
    const currentItems = currentCv[listKey];

    // Unsaved changes are already indexed against `currentCv`.
    if (!versionContent) {
      return oldIndex < currentItems.length ? path : null;
    }

    const versionList = versionContent[listKey];
    if (!Array.isArray(versionList)) {
      return null;
    }

    const versionEntry = versionList[oldIndex] as unknown;
    if (typeof versionEntry !== 'object' || versionEntry === null || Array.isArray(versionEntry)) {
      return null;
    }

    const currentIndex = findEntryIndex(
      listKey,
      versionList,
      oldIndex,
      versionEntry as Record<string, unknown>,
      currentItems,
    );
    if (currentIndex < 0) {
      return null;
    }

    return [listKey, String(currentIndex), ...path.slice(2)];
  }

  return path;
}

function findFieldElement(path: string[]): HTMLElement | null {
  if (typeof document === 'undefined' || path.length === 0) {
    return null;
  }

  // Try exact path first, then parent entry (e.g. `experience.0`), then section.
  for (let len = path.length; len >= 1; len--) {
    const key = path.slice(0, len).join('.');
    const found = document.querySelector<HTMLElement>(`[data-cv-field="${CSS.escape(key)}"]`);
    if (found) {
      return found;
    }
  }

  return null;
}

function openFoldIfClosed(target: HTMLElement): boolean {
  const hiddenWrap = target.closest<HTMLElement>('[hidden]');
  const toggle = hiddenWrap
    ?.closest('section')
    ?.querySelector<HTMLButtonElement>('button[aria-expanded="false"]');
  if (toggle) {
    toggle.click();
    return true;
  }

  return false;
}

function flashElement(element: HTMLElement): void {
  element.classList.remove(FLASH_CLASS);
  // Restart animation if the same field is highlighted twice.
  element.getBoundingClientRect();
  element.classList.add(FLASH_CLASS);
  window.setTimeout(() => {
    element.classList.remove(FLASH_CLASS);
  }, FLASH_MS);
}

/** Scrolls to, opens if folded, focuses, and briefly highlights the form field for `path`. */
export function focusCvField(path: string[]): void {
  const target = findFieldElement(path);
  if (!target) {
    return;
  }

  const opened = openFoldIfClosed(target);
  const apply = () => {
    const current = findFieldElement(path) ?? target;
    if (typeof current.scrollIntoView === 'function') {
      current.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }

    const focusable = current.matches('input, textarea, select, button')
      ? current
      : current.querySelector<HTMLElement>('input, textarea, select, button');
    focusable?.focus();
    flashElement(current);
  };

  if (opened) {
    window.requestAnimationFrame(apply);
  } else {
    apply();
  }
}

/** Highlights the changed form fields and brings the first one into view, without moving the focus. */
export function showCvFields(paths: string[][]): void {
  const first = paths.map(findFieldElement).find((element) => element !== null);
  if (typeof first?.scrollIntoView === 'function') {
    first.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }

  highlightCvFields(paths);
}

/** Briefly highlights all changed form fields after a remote update arrives. */
export function highlightCvFields(paths: string[][]): void {
  for (const path of paths) {
    const target = findFieldElement(path);
    if (target) {
      flashElement(target);
    }
  }
}
