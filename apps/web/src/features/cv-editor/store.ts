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
import {
  GUEST_KEYS,
  normalizeSaved,
  readLegacy,
  removeGuestCv,
  type SavedCv,
} from '../../shared/guestStorage';
import { noSteps, recordStep, sealSteps, stepBack, stepForward, type Steps } from './steps';

export type { SavedCv };
export const STORAGE_KEYS = GUEST_KEYS;

/** What the editor shows: the guest CV in this browser or a CV of the account ("cloud:<id>"). */
export type EditorSource = 'guest' | `cloud:${string}`;

interface Toast {
  id: number;
  message: string;
}

interface EditorState extends Steps {
  cv: CvState;
  saved: SavedCv[];
  hydrated: boolean;
  source: EditorSource | null;
  toast: Toast | null;
  storageError: boolean;
  /** Loads the guest CV and the saved list from this browser. */
  hydrate: () => Promise<void>;
  /** Shows a CV from another source (a CV of the account). */
  load: (source: EditorSource, cv: CvState) => void;
  /** Goes one unsaved edit back; answers with the name to set, null when the step did not change it. */
  undoStep: (name?: string) => { name: string | null } | null;
  /** Makes the unsaved edit that was undone last again. */
  redoStep: (name?: string) => { name: string | null } | null;
  /** Remembers the CV's name before it is changed (the name is not a part of the form). */
  recordName: (before: string) => void;
  /** Ends the current step, so the next edit starts a new one. */
  sealStep: () => void;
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

/** One edit of the form: the state before it becomes a step; `field` joins the typing in one field. */
const edit =
  (field: string | null, change: (cv: CvState) => CvState) =>
  (state: EditorState): Partial<EditorState> => {
    const cv = change(state.cv);
    return cv === state.cv ? {} : { cv, ...recordStep(state, state.cv, field) };
  };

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
  source: null,
  toast: null,
  storageError: false,
  ...noSteps,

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

    // Nothing stored: a fresh form in the language of the CV shown before (or the browser's).
    const lang = getState().cv.settings.lang;
    const cv = mergeState(emptyState(lang), current);
    cv.personal.photo = sanitizePhoto(cv.personal.photo);
    setState({ cv, saved: normalizeSaved(saved), hydrated: true, source: 'guest', ...noSteps });
  },

  load: (source, cv) => {
    setState({ cv, hydrated: true, source, ...noSteps });
  },

  undoStep: (name = '') => {
    const state = getState();
    const step = stepBack(state, state.cv, name);
    if (!step) {
      return null;
    }

    setState({ cv: step.target.cv, ...step.steps });
    return { name: step.target.name };
  },

  redoStep: (name = '') => {
    const state = getState();
    const step = stepForward(state, state.cv, name);
    if (!step) {
      return null;
    }

    setState({ cv: step.target.cv, ...step.steps });
    return { name: step.target.name };
  },

  recordName: (before) => {
    setState((state) => recordStep(state, state.cv, 'name', before));
  },

  sealStep: () => {
    setState(({ past }) => ({ past: sealSteps(past) }));
  },

  setPath: (path, value) => {
    // Only the form fields can be set; anything else (e.g. "__proto__.x" from untyped callers) is ignored.
    const [group = '', field] = path.split('.');
    setState(
      edit(typeof value === 'string' ? path : null, (cv) =>
        mutate(cv, (draft) => {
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
      ),
    );
  },

  updateSettings: (patch) => {
    // Dragging in the colour picker sends many colours: they are one step.
    const field = Object.keys(patch).join() === 'accent' ? 'settings.accent' : null;
    setState(edit(field, (cv) => ({ ...cv, settings: { ...cv.settings, ...patch } })));
  },

  setBreak: (section, on) => {
    setState(
      edit(null, (cv) => ({
        ...cv,
        settings: { ...cv.settings, breaks: { ...cv.settings.breaks, [section]: on } },
      })),
    );
  },

  addItem: (list) => {
    setState(edit(null, (cv) => ({ ...cv, [list]: [...cv[list], {}] })));
  },

  removeItem: (list, index) => {
    setState(edit(null, (cv) => ({ ...cv, [list]: cv[list].filter((_, i) => i !== index) })));
  },

  moveItem: (list, index, direction) => {
    setState(
      edit(null, (cv) => {
        const items = [...cv[list]];
        const target = index + direction;
        const a = items[index];
        const b = items[target];
        if (!a || !b) {
          return cv;
        }

        items[index] = b;
        items[target] = a;
        return { ...cv, [list]: items };
      }),
    );
  },

  setItemField: (list, index, field, value) => {
    setState(
      edit(typeof value === 'string' ? `${list}.${String(index)}.${field}` : null, (cv) => ({
        ...cv,
        [list]: cv[list].map((item, i) => (i === index ? { ...item, [field]: value } : item)),
      })),
    );
  },

  replace: (cv) => {
    const next = mergeState(emptyState(cv.settings.lang), cv);
    next.personal.photo = sanitizePhoto(next.personal.photo);
    setState(edit(null, () => next));
  },

  loadSample: () => {
    setState(edit(null, (cv) => loadSample(cv, createTranslator(cv.settings.lang).t)));
  },

  clear: () => {
    setState(edit(null, (cv) => ({ ...emptyState(cv.settings.lang), settings: cv.settings })));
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

/** Writes what still waits to be stored; false when this browser does not store the CV. */
let storePending = () => Promise.resolve(true);

/** Stores the guest CV now and waits until it is stored (before the page is loaded again). */
export const keepGuestCv = () => storePending();

/**
 * Persists the current CV (debounced) and the saved list to IndexedDB. A pending change is written at
 * once when the page is hidden or closed and when persistence stops (leaving the editor), so quick edits
 * are not lost. Returns the stop function.
 */
export function startPersistence(delayMs = 250): () => void {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let pending: CvState | undefined;
  let writing = Promise.resolve();

  const store = async (key: string, value: unknown) => {
    try {
      await set(key, value);
    } catch {
      useEditorStore.setState({ storageError: true });
    }
  };

  const write = (key: string, value: unknown) => {
    const before = writing;
    const now = store(key, value);
    writing = before.then(() => now);
  };

  const flush = () => {
    clearTimeout(timer);
    if (pending) {
      const cv = pending;
      pending = undefined;
      write(STORAGE_KEYS.current, cv);
    }
  };

  const storeNow = async () => {
    flush();
    await writing;
    return !useEditorStore.getState().storageError;
  };
  storePending = storeNow;

  const onVisibilityChange = () => {
    if (document.visibilityState === 'hidden') {
      flush();
    }
  };

  const unsubscribe = useEditorStore.subscribe((state, previous) => {
    if (state.source === null && previous.source === 'guest') {
      // The guest CV was left on purpose: a change still waiting must not bring it back.
      clearTimeout(timer);
      pending = undefined;
    }

    if (!state.hydrated || state.source !== 'guest') {
      return;
    }

    if (state.cv !== previous.cv) {
      pending = state.cv;
      clearTimeout(timer);
      timer = setTimeout(flush, delayMs);
    }

    if (state.saved !== previous.saved) {
      write(STORAGE_KEYS.saved, state.saved);
    }
  });

  window.addEventListener('pagehide', flush);
  document.addEventListener('visibilitychange', onVisibilityChange);

  return () => {
    unsubscribe();
    window.removeEventListener('pagehide', flush);
    document.removeEventListener('visibilitychange', onVisibilityChange);
    flush();
    if (storePending === storeNow) {
      storePending = () => Promise.resolve(true);
    }
  };
}

/** Leaves the guest CV after it was saved elsewhere: it is removed from this browser. */
export async function leaveGuestCv(): Promise<void> {
  const { cv } = useEditorStore.getState();
  useEditorStore.setState({
    cv: { ...emptyState(cv.settings.lang), settings: cv.settings },
    source: null,
    hydrated: false,
    ...noSteps,
  });
  // Blocked storage: nothing was stored there either.
  await removeGuestCv('current').catch(() => undefined);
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
