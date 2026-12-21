const FLASH_CLASS = 'cv-field-flash';
const FLASH_MS = 2_200;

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

function findFieldElement(path: string[]): HTMLElement | null {
  if (typeof document === 'undefined' || path.length === 0) {
    return null;
  }

  // Try exact path first, then parent entry (e.g. `experience.0`), then section card.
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

/** Briefly highlights all changed form fields after a remote update arrives. */
export function highlightCvFields(paths: string[][]): void {
  for (const path of paths) {
    const target = findFieldElement(path);
    if (target) {
      flashElement(target);
    }
  }
}
