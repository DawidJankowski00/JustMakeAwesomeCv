/** Which sections of the form the user opened or closed, remembered in this browser. */
const KEY = 'jmac:editor:sections';

function readAll(): Record<string, unknown> {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(KEY) ?? '{}');
    return typeof value === 'object' && value !== null ? (value as Record<string, unknown>) : {};
  } catch {
    return {};
  }
}

/** Open or closed by the user before; undefined when they never did. */
export function readFold(id: string): boolean | undefined {
  const value = readAll()[id];
  return typeof value === 'boolean' ? value : undefined;
}

export function writeFold(id: string, open: boolean): void {
  try {
    localStorage.setItem(KEY, JSON.stringify({ ...readAll(), [id]: open }));
  } catch {
    // Blocked or full storage: the section is only not remembered.
  }
}
