import { emptyState, parseCvData, toDocument, type CvState, type Language } from '@jmac/cv-engine';
import { del, get, set } from 'idb-keyval';
import { create } from 'zustand';
import { api, ApiError, newIdempotencyKey, unwrapWithETag } from '../../shared/api';
import { toCvState } from '../../shared/guestStorage';
import { useEditorStore } from './store';

/** Unsaved edits of a CV of the account, kept in this browser until they are saved. */
interface Draft {
  name: string;
  cv: unknown;
}

const draftKey = (cvId: string) => `jmac:cv:draft:${cvId}`;
const serialize = (cv: CvState) => JSON.stringify(cv);

type Phase = 'loading' | 'ready' | 'failed';

export type SaveResult =
  { ok: true; versionNo: number } | { ok: false; conflict: boolean; error: unknown };

interface CloudEditorState {
  cvId: string | null;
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
  /** Compares the editor with the last saved version and keeps a draft of unsaved edits. */
  syncDraft: () => Promise<void>;
  save: (options?: { overwrite?: boolean; fallbackName?: string }) => Promise<SaveResult>;
}

/**
 * State of the editor for a CV stored in the account. Saving is explicit (every save is a new
 * version); edits not saved yet survive reloads as a draft in IndexedDB.
 */
export const useCloudEditor = create<CloudEditorState>()((setState, getState) => ({
  cvId: null,
  phase: 'loading',
  error: null,
  name: '',
  dirty: false,
  saving: false,
  conflict: false,
  draftRestored: false,
  saved: { etag: null, versionNo: 0, json: '', name: '' },

  open: async (cvId, { useDraft = true } = {}) => {
    setState({ cvId, phase: 'loading', error: null, conflict: false, draftRestored: false });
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

      if (getState().cvId !== cvId) {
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
      if (getState().cvId === cvId) {
        setState({ phase: 'failed', error });
      }
    }
  },

  setName: (name) => {
    setState({ name, dirty: true });
  },

  syncDraft: async () => {
    const { cvId, name, saved, phase } = getState();
    if (!cvId || phase !== 'ready') {
      return;
    }

    const { cv } = useEditorStore.getState();
    const dirty = serialize(cv) !== saved.json || name !== saved.name;
    setState({ dirty });
    try {
      await (dirty ? set(draftKey(cvId), { name, cv } satisfies Draft) : del(draftKey(cvId)));
    } catch {
      // Without browser storage the draft lives only in memory; saving still works.
    }
  },

  save: async ({ overwrite = false, fallbackName = 'CV' } = {}) => {
    const { cvId, saving, saved, name } = getState();
    if (!cvId || saving) {
      return { ok: false, conflict: false, error: null };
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
      const json = serialize(cv);
      const stillDirty = serialize(useEditorStore.getState().cv) !== json;
      setState({
        saving: false,
        conflict: false,
        name: cvName,
        dirty: stillDirty,
        saved: { etag: result.etag, versionNo: result.data.versionNo, json, name: cvName },
      });
      if (!stillDirty) {
        await del(draftKey(cvId)).catch(() => undefined);
      }

      return { ok: true, versionNo: result.data.versionNo };
    } catch (error) {
      const conflict = error instanceof ApiError && error.status === 412;
      setState({ saving: false, conflict });
      return { ok: false, conflict, error };
    }
  },
}));
