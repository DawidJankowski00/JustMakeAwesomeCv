import {
  cloneState,
  emptyState,
  parseCvData,
  toDocument,
  type CvState,
  type Language,
} from '@jmac/cv-engine';
import { del, get, set } from 'idb-keyval';
import { create } from 'zustand';
import { api, ApiError, newIdempotencyKey, unwrapWithETag, type Schemas } from '../../shared/api';
import { cloudDraftKey as draftKey } from '../../shared/cloudDrafts';
import { toCvState } from '../../shared/guestStorage';
import type { PollOutcome } from './liveSync';
import { mergeCvVersions } from './mergeCv';
import { newestStepId, noSteps, rebaseSteps, recordStep, stepsAfter } from './steps';
import { useEditorStore } from './store';

/** Unsaved edits of a CV of the account, kept in this browser until they are saved. */
interface Draft {
  name: string;
  cv: unknown;
  /** The saved version the edits were made on; drafts kept by an older version of the app have none. */
  base?: { etag: string | null; versionNo: number; name: string; cv: unknown };
}

type Saved = CloudEditorState['saved'];

/** The version a draft was made on, when it is not the one saved now. */
function olderBase(draft: Draft, saved: Saved): Saved | null {
  const { base } = draft;
  if (!base || typeof base.name !== 'string' || base.versionNo === saved.versionNo) {
    return null;
  }

  const cv = toCvState(base.cv);
  return { etag: base.etag, versionNo: base.versionNo, name: base.name, cv, json: serialize(cv) };
}

const serialize = (cv: CvState) => JSON.stringify(cv);

type Phase = 'loading' | 'ready' | 'failed';

/** `stale`: another CV was opened while the request was running; the result is not about it. */
export type SaveResult =
  | { ok: true; versionNo: number; stale: boolean }
  | { ok: false; conflict: boolean; error: unknown; stale: boolean };

export type StepDirection = 'undo' | 'redo';

/**
 * `edit`: an unsaved edit was taken back or made again; `saved`: the same with a saved change, which
 * made a new version; `changed`: the CV was changed elsewhere, so nothing was done.
 */
export type StepResult =
  | { outcome: 'edit' | 'saved'; before: CvState; after: CvState }
  | { outcome: 'changed' | 'skipped' }
  | { outcome: 'error'; error: unknown };

export type CheckRemoteResult =
  | {
      outcome: 'updated';
      before: { cv: CvState; name: string };
      after: { cv: CvState; name: string; versionNo: number };
    }
  | { outcome: Exclude<PollOutcome, 'updated'> };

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
  /** True while applying a newer remote version to the editor so listeners do not mark it dirty. */
  applyingRemote: boolean;
  /** A save or live update met newer changes made elsewhere in the same place. */
  conflict: boolean;
  /** The CV restored unsaved edits from the draft. */
  draftRestored: boolean;
  /** What was last loaded or saved: compared with the editor to find unsaved changes. */
  saved: {
    etag: string | null;
    versionNo: number;
    json: string;
    cv: CvState;
    name: string;
    /** Whether the API can take back the last saved change, or make one again. */
    canUndo?: boolean;
    canRedo?: boolean;
  };
  open: (cvId: string, options?: { useDraft?: boolean }) => Promise<void>;
  setName: (name: string) => void;
  /**
   * Compares the editor with the last saved version and keeps a draft of unsaved edits.
   * False when there are unsaved edits and this browser could not store them.
   */
  syncDraft: () => Promise<boolean>;
  /**
   * Checks the server for a newer version of the open CV using If-None-Match (304 when unchanged).
   * Merges non-conflicting changes in place and opens the conflict dialog when the same place was
   * edited both locally and elsewhere.
   */
  checkRemote: (signal?: AbortSignal) => Promise<CheckRemoteResult>;
  restoreVersion: (versionNo: number) => Promise<SaveResult>;
  /** One step back or forward: the unsaved edits first, then the saved changes. */
  step: (direction: StepDirection) => Promise<StepResult>;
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
  applyingRemote: false,
  conflict: false,
  draftRestored: false,
  saved: { etag: null, versionNo: 0, json: '', cv: emptyState('en'), name: '' },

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
      const saved = {
        etag,
        versionNo: data.versionNo,
        json: serialize(serverCv),
        cv: cloneState(serverCv),
        name: data.name,
        canUndo: data.canUndo,
        canRedo: data.canRedo,
      };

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

      const pending =
        draft && typeof draft.name === 'string'
          ? { name: draft.name, cv: toCvState(draft.cv), base: olderBase(draft, saved) }
          : null;
      let edited = pending ?? { name: data.name, cv: serverCv };
      if (pending?.base) {
        // The CV was changed elsewhere since: join both, as a live change does.
        const merged = mergeCvVersions(pending.base, pending, { cv: serverCv, name: data.name });
        if (merged.conflict) {
          // The same place was changed in both. The older version stays the base until the user
          // chooses, so neither a save nor another reload goes over the newer one without a question.
          useEditorStore.getState().load(`cloud:${cvId}`, pending.cv);
          setState({
            phase: 'ready',
            saved: pending.base,
            name: pending.name,
            dirty: true,
            draftRestored: true,
            conflict: true,
          });
          return;
        }

        edited = merged;
      }

      // A draft that differs from the saved version holds edits that were not saved yet.
      const restore = serialize(edited.cv) !== saved.json || edited.name !== data.name;
      useEditorStore.getState().load(`cloud:${cvId}`, restore ? edited.cv : serverCv);
      setState({
        phase: 'ready',
        saved,
        name: restore ? edited.name : data.name,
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
    useEditorStore.getState().recordName(getState().name);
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
      const { etag, versionNo } = saved;
      const base = { etag, versionNo, name: saved.name, cv: saved.cv };
      await (dirty ? set(draftKey(cvId), { name, cv, base } satisfies Draft) : del(draftKey(cvId)));
      return true;
    } catch {
      // Without browser storage the draft lives only in memory; saving still works.
      return !dirty;
    }
  },

  checkRemote: async (signal) => {
    const start = getState();
    if (!start.cvId || start.phase !== 'ready' || start.saving || start.conflict) {
      return { outcome: 'skipped' };
    }

    const { cvId, session } = start;
    const startEtag = start.saved.etag;
    const startVersionNo = start.saved.versionNo;

    let data: Schemas['CvResponse'] | undefined;
    let response: Response;
    try {
      const result = await api.GET('/api/v1/cvs/{id}', {
        params: { path: { id: cvId } },
        ...(startEtag ? { headers: { 'If-None-Match': startEtag } } : {}),
        ...(signal ? { signal } : {}),
      });
      data = result.data;
      response = result.response;
    } catch {
      return { outcome: signal?.aborted ? 'skipped' : 'error' };
    }

    if (response.status === 304) {
      return { outcome: 'unchanged' };
    }

    if (!response.ok || !data) {
      return { outcome: 'error' };
    }

    const now = getState();
    // Ignore responses that belong to another CV, an in-flight save, or an already superseded version.
    if (
      now.session !== session ||
      now.phase !== 'ready' ||
      now.saving ||
      now.conflict ||
      now.saved.etag !== startEtag ||
      now.saved.versionNo !== startVersionNo ||
      useEditorStore.getState().source !== `cloud:${cvId}`
    ) {
      return { outcome: 'skipped' };
    }

    const remoteEtag = response.headers.get('ETag');
    if (remoteEtag && remoteEtag === now.saved.etag && data.versionNo === now.saved.versionNo) {
      return { outcome: 'unchanged' };
    }

    const lang: Language = data.language === 'pl' ? 'pl' : 'en';
    const parsed = parseCvData(data.content, lang);
    const remoteCv = parsed.ok ? parsed.state : emptyState(lang);
    const remoteJson = serialize(remoteCv);

    // Nothing actually differs from our last saved snapshot (e.g. an identical version or ETag refresh).
    if (
      remoteJson === now.saved.json &&
      data.name === now.saved.name &&
      data.versionNo === now.saved.versionNo
    ) {
      if (remoteEtag !== now.saved.etag) {
        setState({ saved: { ...now.saved, etag: remoteEtag } });
      }
      return { outcome: 'unchanged' };
    }

    const localCv = useEditorStore.getState().cv;
    const localName = now.name;
    const base = { cv: now.saved.cv, name: now.saved.name };
    const remote = { cv: remoteCv, name: data.name };
    const merged = mergeCvVersions(base, { cv: localCv, name: localName }, remote);

    if (merged.conflict) {
      setState({ conflict: true });
      return { outcome: 'conflict' };
    }

    const nextSaved = {
      etag: remoteEtag,
      versionNo: data.versionNo,
      json: remoteJson,
      cv: cloneState(remoteCv),
      name: data.name,
      canUndo: data.canUndo,
      canRedo: data.canRedo,
    };
    const mergedJson = serialize(merged.cv);
    const stillDirty = mergedJson !== remoteJson || merged.name !== data.name;

    setState({ applyingRemote: true });
    try {
      useEditorStore.setState((editor) => rebaseSteps(editor, base.cv, remoteCv));
      if (mergedJson !== serialize(localCv)) {
        useEditorStore.setState({ cv: merged.cv });
      }
      setState({
        saved: nextSaved,
        name: merged.name,
        dirty: stillDirty,
        conflict: false,
      });
    } finally {
      setState({ applyingRemote: false });
    }

    await getState().syncDraft();
    return {
      outcome: 'updated',
      before: base,
      after: { cv: remoteCv, name: data.name, versionNo: data.versionNo },
    };
  },

  restoreVersion: (versionNo) =>
    showVersion((cvId) =>
      api.POST('/api/v1/cvs/{id}/versions/{versionNo}/restore', {
        params: { path: { id: cvId, versionNo } },
      }),
    ),

  step: async (direction) => {
    const { cvId, saving, conflict, phase, saved, name } = getState();
    if (!cvId || phase !== 'ready' || saving || conflict) {
      return { outcome: 'skipped' };
    }

    const editor = useEditorStore.getState();
    const before = editor.cv;
    const unsaved = serialize(before) !== saved.json || name !== saved.name;
    let done = direction === 'undo' ? editor.undoStep(name) : editor.redoStep(name);
    if (!done && direction === 'undo' && unsaved) {
      // Edits without a step (restored from the draft): back to the saved version, as one step.
      useEditorStore.setState((state) => recordStep(state, saved.cv, null, saved.name));
      done = useEditorStore.getState().undoStep(name);
    }

    if (done) {
      const nameNow = done.name ?? name;
      const after = useEditorStore.getState().cv;
      setState({
        name: nameNow,
        dirty: serialize(after) !== saved.json || nameNow !== saved.name,
      });
      return { outcome: 'edit', before, after };
    }

    if (unsaved || !(direction === 'undo' ? saved.canUndo : saved.canRedo)) {
      return { outcome: 'skipped' };
    }

    const headers = {
      'If-Match': saved.etag ?? '',
      'Idempotency-Key': newIdempotencyKey(),
    };
    const result = await showVersion(
      (id) =>
        direction === 'undo'
          ? api.POST('/api/v1/cvs/{id}/undo', { params: { path: { id } }, headers })
          : api.POST('/api/v1/cvs/{id}/redo', { params: { path: { id } }, headers }),
      direction,
    );
    if (result.stale) {
      return { outcome: 'skipped' };
    }

    if (!result.ok) {
      return result.conflict ? { outcome: 'changed' } : { outcome: 'error', error: result.error };
    }

    return { outcome: 'saved', before, after: getState().saved.cv };
  },

  save: async ({ overwrite = false, fallbackName = 'CV' } = {}) => {
    const { cvId, session, saving, saved, name, phase } = getState();
    if (!cvId || saving || phase !== 'ready') {
      return { ok: false, conflict: false, error: null, stale: false };
    }

    setState({ saving: true });
    useEditorStore.getState().sealStep();
    const lastStep = newestStepId();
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

      // The saved edits are a version now, undone through the API; later ones keep their steps.
      useEditorStore.setState(({ past, future, savedUndone }) => ({
        past: stepsAfter(past, lastStep),
        future: savedUndone > 0 ? [] : future,
        savedUndone: 0,
      }));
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
        saved: {
          etag: result.etag,
          versionNo: result.data.versionNo,
          json,
          cv: cloneState(cv),
          name: cvName,
          canUndo: result.data.canUndo,
          canRedo: result.data.canRedo,
        },
      });
      // Deletes the draft, or keeps the later edits on top of the version just saved.
      await getState().syncDraft();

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

/**
 * Asks the API for another version of the open CV (an older one, an undo or a redo: each is a new
 * version) and shows it. Edits typed while the request was running stay as unsaved edits.
 */
async function showVersion(
  request: (cvId: string) => Parameters<typeof unwrapWithETag<Schemas['CvResponse']>>[0],
  direction: StepDirection | null = null,
): Promise<SaveResult> {
  const { getState, setState } = useCloudEditor;
  const { cvId, session, saving, phase } = getState();
  if (!cvId || saving || phase !== 'ready') {
    return { ok: false, conflict: false, error: null, stale: false };
  }

  const beforeCv = cloneState(useEditorStore.getState().cv);
  const beforeJson = serialize(beforeCv);
  const beforeName = getState().name;

  useEditorStore.getState().sealStep();
  const lastStep = newestStepId();
  // Edits typed meanwhile keep their steps, on top of the version shown now.
  const settleSteps = (shown: CvState) => {
    useEditorStore.setState((editor) => {
      const past = stepsAfter(editor.past, lastStep);
      if (past.length > 0 || direction === null) {
        return rebaseSteps({ ...noSteps, past }, beforeCv, shown);
      }

      const { future, savedUndone } = editor;
      return {
        past,
        future,
        savedUndone:
          future.length === 0 ? 0 : Math.max(0, savedUndone + (direction === 'undo' ? 1 : -1)),
      };
    });
  };

  setState({ saving: true });
  try {
    const { data, etag } = await unwrapWithETag(request(cvId));
    if (getState().session !== session) {
      return { ok: true, versionNo: data.versionNo, stale: true };
    }

    const lang: Language = data.language === 'pl' ? 'pl' : 'en';
    const parsed = parseCvData(data.content, lang);
    const restoredCv = parsed.ok ? parsed.state : emptyState(lang);
    const restoredJson = serialize(restoredCv);
    const nextSaved = {
      etag,
      versionNo: data.versionNo,
      json: restoredJson,
      cv: cloneState(restoredCv),
      name: data.name,
      canUndo: data.canUndo,
      canRedo: data.canRedo,
    };
    settleSteps(restoredCv);

    const nowCv = useEditorStore.getState().cv;
    const nowName = getState().name;
    const editedWhileRunning = serialize(nowCv) !== beforeJson || nowName !== beforeName;

    if (editedWhileRunning) {
      const merged = mergeCvVersions(
        { cv: beforeCv, name: beforeName },
        { cv: nowCv, name: nowName },
        { cv: restoredCv, name: data.name },
      );

      setState({ applyingRemote: true });
      try {
        if (!merged.conflict) {
          if (serialize(merged.cv) !== serialize(nowCv)) {
            useEditorStore.setState({ cv: merged.cv });
          }
          setState({
            saving: false,
            conflict: false,
            name: merged.name,
            dirty: serialize(merged.cv) !== restoredJson || merged.name !== data.name,
            saved: nextSaved,
          });
        } else {
          // Same field was typed while restore ran: keep user's text as unsaved edits and ask.
          setState({
            saving: false,
            conflict: true,
            dirty: true,
            saved: nextSaved,
          });
        }
      } finally {
        setState({ applyingRemote: false });
      }

      await getState().syncDraft();
      return { ok: true, versionNo: data.versionNo, stale: false };
    }

    setState({ applyingRemote: true });
    try {
      useEditorStore.setState({ cv: restoredCv });
      setState({
        saving: false,
        conflict: false,
        name: data.name,
        dirty: false,
        saved: nextSaved,
      });
    } finally {
      setState({ applyingRemote: false });
    }

    await del(draftKey(cvId)).catch(() => undefined);
    return { ok: true, versionNo: data.versionNo, stale: false };
  } catch (error) {
    const conflict = error instanceof ApiError && error.status === 412;
    const stale = getState().session !== session;
    if (!stale) {
      // A refused undo or redo changed nothing: the newer version is loaded, there is nothing to choose.
      setState({ saving: false, conflict: conflict && direction === null });
    }
    return { ok: false, conflict, error, stale };
  }
}

const initialState = useCloudEditor.getState();

/** Restores the initial state (tests). */
export function resetCloudEditor(): void {
  useCloudEditor.setState(initialState, true);
}
