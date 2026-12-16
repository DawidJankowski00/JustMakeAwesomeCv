import { useState } from 'react';

/** Where each page remembers, in this browser, what the user opened or closed. */
const STORES = {
  editor: 'jmac:editor:sections',
  offers: 'jmac:offers:sections',
  profile: 'jmac:profile:sections',
} as const;

export type FoldStore = keyof typeof STORES;

function readAll(store: FoldStore): Record<string, unknown> {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(STORES[store]) ?? '{}');
    return typeof value === 'object' && value !== null ? (value as Record<string, unknown>) : {};
  } catch {
    return {};
  }
}

function read(store: FoldStore, id: string): boolean | undefined {
  const value = readAll(store)[id];
  return typeof value === 'boolean' ? value : undefined;
}

function write(store: FoldStore, id: string, open: boolean): void {
  try {
    localStorage.setItem(STORES[store], JSON.stringify({ ...readAll(store), [id]: open }));
  } catch {
    // Blocked or full storage: the part is only not remembered.
  }
}

/** Open or closed as the user left it (undefined when they never chose), and a way to change and remember it. */
export function useFold(
  store: FoldStore,
  id: string,
): [chosen: boolean | undefined, choose: (open: boolean) => void] {
  const [chosen, setChosen] = useState(() => read(store, id));
  return [
    chosen,
    (open) => {
      setChosen(open);
      write(store, id, open);
    },
  ];
}
