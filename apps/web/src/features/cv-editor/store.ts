import {
  cloneState,
  createTranslator,
  detectLanguage,
  emptyState,
  loadSample,
  mergeState,
  sanitizePhoto,
  type CvState,
  type Extra,
  type ListKey,
  type Personal,
  type Settings,
} from '@jmac/cv-engine';
import { del, get, set } from 'idb-keyval';
import { create } from 'zustand';

/** A CV saved in this browser (guest mode). */
export interface SavedCv {
  id: string;
  name: string;
  updatedAt: number;
  data: CvState;
}

export const STORAGE_KEYS = {
  current: 'jmac:cv:current',
  saved: 'jmac:cv:saved',
  /** Keys of the original CVMaker, migrated once when the app runs on the same origin. */
  legacyCurrent: 'cvmaker:v1',
  legacySaved: 'cvmaker:saved:v1',
} as const;

interface Toast {
  id: number;
  message: string;
}

interface EditorState {
  cv: CvState;
  saved: SavedCv[];
  hydrated: boolean;
  toast: Toast | null;
  storageError: boolean;
  hydrate: () => Promise<void>;
  /** Sets a form field by its path, e.g. "personal.fullName" or "extra.disability". */
  setPath: (path: FieldPath, value: string | boolean) => void;
  updateSettings: (patch: Partial<Settings>) => void;
  setBreak: (section: string, on: boolean) => void;
  addItem: (list: ListKey) => void;
  removeItem: (list: ListKey, index: number) => void;
  moveItem: (list: ListKey, index: number, direction: -1 | 1) => void;
  setItemField: (list: ListKey, index: number, field: string, value: string | boolean) => void;
  replace: (cv: CvState) => void;
  loadSample: () => void;
  clear: () => void;
  saveCurrent: (name: string) => SavedCv;
  overwriteSaved: (id: string) => void;
  deleteSaved: (id: string) => void;
  loadSaved: (id: string) => SavedCv | undefined;
  showToast: (message: string) => void;
}

const TEXT_FIELDS = ['summary', 'skills', 'interests', 'consent'] as const;
const PERSONAL_FIELDS = Object.keys(emptyState().personal) as (keyof Personal)[];

/** Paths of the form fields that `setPath` can change. */
export type FieldPath =
  (typeof TEXT_FIELDS)[number] | `personal.${keyof Personal}` | `extra.${keyof Extra}`;

const newId = () => Date.now().toString(36) + Math.random().toString(36).slice(2, 6);

function readLegacy(key: string): unknown {
  try {
    const raw = localStorage.getItem(key);
    return raw ? (JSON.parse(raw) as unknown) : undefined;
  } catch {
    return undefined;
  }
}

function normalizeSaved(list: unknown): SavedCv[] {
  if (!Array.isArray(list)) {
    return [];
  }

  return list
    .filter((item): item is Record<string, unknown> => typeof item === 'object' && item !== null)
    .map((item) => {
      const data = mergeState(emptyState(), item.data);
      data.personal.photo = sanitizePhoto(data.personal.photo);
      return {
        id: typeof item.id === 'string' ? item.id : newId(),
        name: typeof item.name === 'string' ? item.name : 'CV',
        updatedAt: typeof item.updatedAt === 'number' ? item.updatedAt : Date.now(),
        data,
      };
    });
}

/** Applies a mutation to a deep copy, so React sees a new object. */
const mutate = (cv: CvState, change: (draft: CvState) => void): CvState => {
  const draft = cloneState(cv);
  change(draft);
  return draft;
};

export const useEditorStore = create<EditorState>()((setState, getState) => ({
  cv: emptyState(detectLanguage(typeof navigator === 'undefined' ? undefined : navigator.language)),
  saved: [],
  hydrated: false,
  toast: null,
  storageError: false,

  hydrate: async () => {
    let current: unknown;
    let saved: unknown;
    try {
      current = await get(STORAGE_KEYS.current);
      saved = await get(STORAGE_KEYS.saved);
    } catch {
      setState({ storageError: true });
    }

    current ??= readLegacy(STORAGE_KEYS.legacyCurrent);
    saved ??= readLegacy(STORAGE_KEYS.legacySaved);

    const base = getState().cv;
    const cv = current === undefined ? base : mergeState(emptyState(base.settings.lang), current);
    cv.personal.photo = sanitizePhoto(cv.personal.photo);
    setState({ cv, saved: normalizeSaved(saved), hydrated: true });
  },

  setPath: (path, value) => {
    // Only the form fields can be set; anything else (e.g. "__proto__.x" from untyped callers) is ignored.
    const [group = '', field] = path.split('.');
    setState(({ cv }) => ({
      cv: mutate(cv, (draft) => {
        if (field === undefined && (TEXT_FIELDS as readonly string[]).includes(group)) {
          draft[group as (typeof TEXT_FIELDS)[number]] = String(value);
        } else if (group === 'personal' && (PERSONAL_FIELDS as string[]).includes(field ?? '')) {
          draft.personal[field as keyof Personal] = String(value);
        } else if (group === 'extra' && field === 'disability') {
          draft.extra.disability = value === true;
        } else if (group === 'extra' && (field === 'disabilityDegree' || field === 'other')) {
          draft.extra[field] = String(value);
        }
      }),
    }));
  },

  updateSettings: (patch) => {
    setState(({ cv }) => ({ cv: { ...cv, settings: { ...cv.settings, ...patch } } }));
  },

  setBreak: (section, on) => {
    setState(({ cv }) => ({
      cv: { ...cv, settings: { ...cv.settings, breaks: { ...cv.settings.breaks, [section]: on } } },
    }));
  },

  addItem: (list) => {
    setState(({ cv }) => ({ cv: { ...cv, [list]: [...cv[list], {}] } }));
  },

  removeItem: (list, index) => {
    setState(({ cv }) => ({ cv: { ...cv, [list]: cv[list].filter((_, i) => i !== index) } }));
  },

  moveItem: (list, index, direction) => {
    setState(({ cv }) => {
      const items = [...cv[list]];
      const target = index + direction;
      const a = items[index];
      const b = items[target];
      if (!a || !b) {
        return {};
      }

      items[index] = b;
      items[target] = a;
      return { cv: { ...cv, [list]: items } };
    });
  },

  setItemField: (list, index, field, value) => {
    setState(({ cv }) => ({
      cv: {
        ...cv,
        [list]: cv[list].map((item, i) => (i === index ? { ...item, [field]: value } : item)),
      },
    }));
  },

  replace: (cv) => {
    const next = mergeState(emptyState(cv.settings.lang), cv);
    next.personal.photo = sanitizePhoto(next.personal.photo);
    setState({ cv: next });
  },

  loadSample: () => {
    const { cv } = getState();
    setState({ cv: loadSample(cv, createTranslator(cv.settings.lang).t) });
  },

  clear: () => {
    const { cv } = getState();
    setState({ cv: { ...emptyState(cv.settings.lang), settings: cv.settings } });
  },

  saveCurrent: (name) => {
    const entry: SavedCv = {
      id: newId(),
      name,
      updatedAt: Date.now(),
      data: cloneState(getState().cv),
    };
    setState(({ saved }) => ({ saved: [entry, ...saved] }));
    return entry;
  },

  overwriteSaved: (id) => {
    const data = cloneState(getState().cv);
    setState(({ saved }) => ({
      saved: saved.map((item) =>
        item.id === id ? { ...item, data, updatedAt: Date.now() } : item,
      ),
    }));
  },

  deleteSaved: (id) => {
    setState(({ saved }) => ({ saved: saved.filter((item) => item.id !== id) }));
  },

  loadSaved: (id) => {
    const item = getState().saved.find((entry) => entry.id === id);
    if (item) {
      getState().replace(cloneState(item.data));
    }

    return item;
  },

  showToast: (message) => {
    setState({ toast: { id: Date.now(), message } });
  },
}));

/**
 * Persists the current CV (debounced) and the saved list to IndexedDB. A pending change is written at
 * once when the page is hidden or closed and when persistence stops (leaving the editor), so quick edits
 * are not lost. Returns the stop function.
 */
export function startPersistence(delayMs = 250): () => void {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let pending: CvState | undefined;

  const write = async (key: string, value: unknown) => {
    try {
      await set(key, value);
    } catch {
      useEditorStore.setState({ storageError: true });
    }
  };

  const flush = () => {
    clearTimeout(timer);
    if (pending) {
      const cv = pending;
      pending = undefined;
      void write(STORAGE_KEYS.current, cv);
    }
  };

  const onVisibilityChange = () => {
    if (document.visibilityState === 'hidden') {
      flush();
    }
  };

  const unsubscribe = useEditorStore.subscribe((state, previous) => {
    if (!state.hydrated) {
      return;
    }

    if (state.cv !== previous.cv) {
      pending = state.cv;
      clearTimeout(timer);
      timer = setTimeout(flush, delayMs);
    }

    if (state.saved !== previous.saved) {
      void write(STORAGE_KEYS.saved, state.saved);
    }
  });

  window.addEventListener('pagehide', flush);
  document.addEventListener('visibilitychange', onVisibilityChange);

  return () => {
    unsubscribe();
    window.removeEventListener('pagehide', flush);
    document.removeEventListener('visibilitychange', onVisibilityChange);
    flush();
  };
}

const initialState = useEditorStore.getState();

/** Restores the initial store state (used by tests). */
export function resetEditorStore(): void {
  useEditorStore.setState(initialState, true);
}

/** Removes everything this app stored in the browser (used by tests). */
export async function clearStorage(): Promise<void> {
  await Promise.all([del(STORAGE_KEYS.current), del(STORAGE_KEYS.saved)]);
}
