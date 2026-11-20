import { browser } from 'wxt/browser';

/**
 * Typed access to extension storage. `session` (cleared when the browser closes, not visible to
 * content scripts) holds the access token, drafts and the duplicate cache; `local` holds settings,
 * the offline queue and the list of recently saved offers.
 */
export type Area = 'local' | 'session';

export async function read<T>(area: Area, key: string): Promise<T | undefined> {
  const values = await browser.storage[area].get(key);
  return values[key] as T | undefined;
}

export async function write(area: Area, key: string, value: unknown): Promise<void> {
  await browser.storage[area].set({ [key]: value });
}

export async function remove(area: Area, ...keys: string[]): Promise<void> {
  await browser.storage[area].remove(keys);
}

/** Calls `listener` with the new value whenever `key` changes; returns the unsubscribe function. */
export function watch(area: Area, key: string, listener: (value: unknown) => void): () => void {
  const onChanged = (changes: Record<string, { newValue?: unknown }>, areaName: string) => {
    const change = changes[key];
    if (areaName === area && change) {
      listener(change.newValue);
    }
  };

  browser.storage.onChanged.addListener(onChanged);
  return () => {
    browser.storage.onChanged.removeListener(onChanged);
  };
}
