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

/** Removes every key that starts with `prefix` (e.g. the drafts of all tabs). */
export async function removePrefixed(area: Area, prefix: string): Promise<void> {
  const keys = Object.keys(await browser.storage[area].get(null)).filter((key) =>
    key.startsWith(prefix),
  );
  if (keys.length > 0) {
    await browser.storage[area].remove(keys);
  }
}

const pending = new Map<string, Promise<unknown>>();

/**
 * Read-modify-write of one key, one change at a time: the service worker handles several messages at
 * once (two tabs saving, a flush and a save), and unserialized writes would lose each other's changes.
 * Returning undefined removes the key.
 */
export function update<T>(
  area: Area,
  key: string,
  change: (value: T | undefined) => T | undefined,
): Promise<T | undefined> {
  const id = `${area}:${key}`;
  const run = (pending.get(id) ?? Promise.resolve()).then(async () => {
    const next = change(await read<T>(area, key));
    await (next === undefined ? remove(area, key) : write(area, key, next));
    return next;
  });
  pending.set(
    id,
    run.catch(() => undefined),
  );
  return run;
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
