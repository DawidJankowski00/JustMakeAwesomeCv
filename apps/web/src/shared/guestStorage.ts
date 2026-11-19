import { emptyState, hasContent, mergeState, sanitizePhoto, type CvState } from '@jmac/cv-engine';
import { del, get, set } from 'idb-keyval';

/** Where guest mode keeps CVs: IndexedDB, plus the localStorage keys of the original CVMaker. */
export const GUEST_KEYS = {
  current: 'jmac:cv:current',
  saved: 'jmac:cv:saved',
  /** Keys of the original CVMaker, migrated once when the app runs on the same origin. */
  legacyCurrent: 'cvmaker:v1',
  legacySaved: 'cvmaker:saved:v1',
} as const;

/** A CV saved in this browser (guest mode). */
export interface SavedCv {
  id: string;
  name: string;
  updatedAt: number;
  data: CvState;
}

const newId = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 6);

export function readLegacy(key: string): unknown {
  try {
    const raw = localStorage.getItem(key);
    return raw ? (JSON.parse(raw) as unknown) : undefined;
  } catch {
    return undefined;
  }
}

function removeLegacy(key: string): void {
  try {
    localStorage.removeItem(key);
  } catch {
    // Storage blocked: nothing to remove.
  }
}

export function toCvState(data: unknown): CvState {
  const cv = mergeState(emptyState(), data);
  cv.personal.photo = sanitizePhoto(cv.personal.photo);
  return cv;
}

export function normalizeSaved(list: unknown): SavedCv[] {
  if (!Array.isArray(list)) {
    return [];
  }

  return list
    .filter((item): item is Record<string, unknown> => typeof item === 'object' && item !== null)
    .map((item) => ({
      id: typeof item.id === 'string' ? item.id : newId(),
      name: typeof item.name === 'string' ? item.name : 'CV',
      updatedAt: typeof item.updatedAt === 'number' ? item.updatedAt : Date.now(),
      data: toCvState(item.data),
    }));
}

/** Raw guest data: this app's IndexedDB entries, otherwise the original CVMaker's localStorage. */
export async function readGuestData(): Promise<{ current: unknown; saved: unknown }> {
  // IndexedDB can be blocked (private mode, policies): then only the localStorage keys are left.
  const read = (key: string) => get<unknown>(key).catch(() => undefined);
  const current = (await read(GUEST_KEYS.current)) ?? readLegacy(GUEST_KEYS.legacyCurrent);
  const saved = (await read(GUEST_KEYS.saved)) ?? readLegacy(GUEST_KEYS.legacySaved);
  return { current, saved };
}

/** A guest CV that can be moved to the account. */
export interface GuestCv {
  /** "current" for the CV open in the guest editor, otherwise the saved CV's id. */
  id: string;
  name: string | null;
  data: CvState;
}

/** Guest CVs with content, for moving them to the account. */
export async function readGuestCvs(): Promise<GuestCv[]> {
  const { current, saved } = await readGuestData();
  const list: GuestCv[] = normalizeSaved(saved).map(({ id, name, data }) => ({ id, name, data }));
  if (current !== undefined) {
    const data = toCvState(current);
    if (hasContent(data)) {
      list.unshift({ id: 'current', name: null, data });
    }
  }

  return list;
}

/** Removes one guest CV after it has been moved to the account. */
export async function removeGuestCv(id: string): Promise<void> {
  if (id === 'current') {
    await del(GUEST_KEYS.current);
    removeLegacy(GUEST_KEYS.legacyCurrent);
    return;
  }

  const { saved } = await readGuestData();
  await set(
    GUEST_KEYS.saved,
    normalizeSaved(saved).filter((item) => item.id !== id),
  );
  removeLegacy(GUEST_KEYS.legacySaved);
}
