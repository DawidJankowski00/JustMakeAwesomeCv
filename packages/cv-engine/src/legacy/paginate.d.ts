export function paginate(
  master: HTMLElement,
  options?: { scale?: number; breaks?: Record<string, boolean | undefined> },
): { pages: HTMLElement[] };
