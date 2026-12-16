import { emptyState, parseCvData, toDocument, type CvState, type Language } from '@jmac/cv-engine';
import { del, get, set } from 'idb-keyval';
import { create } from 'zustand';
import { api, ApiError, newIdempotencyKey, unwrapWithETag } from '../../shared/api';
import { cloudDraftKey as draftKey } from '../../shared/cloudDrafts';
import { toCvState } from '../../shared/guestStorage';
import { useEditorStore } from './store';

/** Unsaved edits of a CV of the account, kept in this browser until they are saved. */
interface Draft {
  name: string;
  cv: unknown;
}

const serialize = (cv: CvState) => JSON.stringify(cv);

type Phase = 'loading' | 'ready' | 'failed';

/** `stale`: another CV was opened while the request was running; the result is not about it. */
export type SaveResult =
  | { ok: true; versionNo: number; stale: boolean }
  | { ok: false; conflict: boolean; error: unknown; stale: boolean };

interface CloudEditorState {
  cvId: string | null;
  /**
   * Increases with every `open`: a response that arrives after another CV (or the same CV again) was
   * opened belongs to an older session and must not change the state.
   */
  session: number;
  phase: Phase;
  error: unknown;
  name: string;
  dirty: boolean;
  saving: boolean;
  /** A save met newer changes made elsewhere (412). */
  conflict: boolean;
  /** The CV restored unsaved edits from the draft. */
  draftRestored: boolean;
  /** What was last loaded or saved: compared with the editor to find unsaved changes. */
  saved: { etag: string | null; versionNo: number; json: string; name: string };
  open: (cvId: string, options?: { useDraft?: boolean }) => Promise<void>;
  setName: (name: string) => void;
  /**
   * Compares the editor with the last saved version and keeps a draft of unsaved edits.
   * False when there are unsaved edits and this browser could not store them.
   */
  syncDraft: () => Promise<boolean>;
  save: (options?: { overwrite?: boolean; fallbackName?: string }) => Promise<SaveResult>;
}

/**
 * State of the editor for a CV stored in the account. Saving is explicit (every save is a new
 * version); edits not saved yet survive reloads as a draft in IndexedDB.
 */
export const useCloudEditor = create<CloudEditorState>()((setState, getState) => ({
  cvId: null,
  session: 0,
  phase: 'loading',
  error: null,
  name: '',
  dirty: false,
  saving: false,
  conflict: false,
  draftRestored: false,
  saved: { etag: null, versionNo: 0, json: '', name: '' },

  open: async (cvId, { useDraft = true } = {}) => {
    const session = getState().session + 1;
    setState({
      cvId,
      session,
      phase: 'loading',
      error: null,
      saving: false,
      conflict: false,
      draftRestored: false,
    });
    const current = () => getState().session === session;
    try {
      const { data, etag } = await unwrapWithETag(
        api.GET('/api/v1/cvs/{id}', { params: { path: { id: cvId } } }),
      );
      const lang: Language = data.language === 'pl' ? 'pl' : 'en';
      const parsed = parseCvData(data.content, lang);
      const serverCv = parsed.ok ? parsed.state : emptyState(lang);
      const saved = { etag, versionNo: data.versionNo, json: serialize(serverCv), name: data.name };

      let draft: Draft | undefined;
      try {
        if (useDraft) {
          draft = await get<Draft>(draftKey(cvId));
        } else {
          await del(draftKey(cvId));
        }
      } catch {
        draft = undefined;
      }

      if (!current()) {
        return;
      }

      // A draft that differs from the saved version holds edits that were not saved yet.
      const pending =
        draft && typeof draft.name === 'string'
          ? { name: draft.name, cv: toCvState(draft.cv) }
          : null;
      const restore =
        pending !== null && (serialize(pending.cv) !== saved.json || pending.name !== data.name);

      useEditorStore.getState().load(`cloud:${cvId}`, restore ? pending.cv : serverCv);
      setState({
        phase: 'ready',
        saved,
        name: restore ? pending.name : data.name,
        dirty: restore,
        draftRestored: restore,
      });
    } catch (error) {
      if (current()) {
        setState({ phase: 'failed', error });
      }
    }
  },

  setName: (name) => {
    setState({ name, dirty: true });
  },

  syncDraft: async () => {
    const { cvId, name, saved, phase } = getState();
    const { cv, source } = useEditorStore.getState();
    // The editor may already show another CV (or the guest CV): never store that as this CV's draft.
    if (!cvId || phase !== 'ready' || source !== `cloud:${cvId}`) {
      return true;
    }

    const dirty = serialize(cv) !== saved.json || name !== saved.name;
    setState({ dirty });
    try {
      await (dirty ? set(draftKey(cvId), { name, cv } satisfies Draft) : del(draftKey(cvId)));
      return true;
    } catch {
      // Without browser storage the draft lives only in memory; saving still works.
      return !dirty;
    }
  },

  save: async ({ overwrite = false, fallbackName = 'CV' } = {}) => {
    const { cvId, session, saving, saved, name, phase } = getState();
    if (!cvId || saving || phase !== 'ready') {
      return { ok: false, conflict: false, error: null, stale: false };
    }

    setState({ saving: true });
    const { cv } = useEditorStore.getState();
    const cvName = name.trim() || fallbackName;
    try {
      const result = await unwrapWithETag(
        api.PUT('/api/v1/cvs/{id}', {
          params: { path: { id: cvId } },
          body: { name: cvName, content: toDocument(cv), changeNote: null },
          headers: {
            'Idempotency-Key': newIdempotencyKey(),
            ...(saved.etag && !overwrite ? { 'If-Match': saved.etag } : {}),
          },
        }),
      );
      if (getState().session !== session) {
        // Another CV was opened meanwhile. The version is saved; a leftover draft of this CV equals it
        // now and is ignored when the CV is opened again.
        return { ok: true, versionNo: result.data.versionNo, stale: true };
      }

      const json = serialize(cv);
      // Edits made while the request was running (content or name) stay unsaved.
      const nameNow = getState().name;
      const nameChanged = nameNow !== name;
      const stillDirty = serialize(useEditorStore.getState().cv) !== json || nameChanged;
      setState({
        saving: false,
        conflict: false,
        name: nameChanged ? nameNow : cvName,
        dirty: stillDirty,
        saved: { etag: result.etag, versionNo: result.data.versionNo, json, name: cvName },
      });
      if (!stillDirty) {
        await del(draftKey(cvId)).catch(() => undefined);
      }

      return { ok: true, versionNo: result.data.versionNo, stale: false };
    } catch (error) {
      const conflict = error instanceof ApiError && error.status === 412;
      const stale = getState().session !== session;
      if (!stale) {
        setState({ saving: false, conflict });
      }

      return { ok: false, conflict, error, stale };
    }
  },
}));

const initialState = useCloudEditor.getState();

/** Restores the initial state (tests). */
export function resetCloudEditor(): void {
  useCloudEditor.setState(initialState, true);
}
