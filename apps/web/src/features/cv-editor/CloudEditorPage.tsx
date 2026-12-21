import { toDocument } from '@jmac/cv-engine';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useBlocker, useNavigate, useParams } from '@tanstack/react-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, errorKey, unwrapWithETag } from '../../shared/api';
import { useSignInWhenSignedOut } from '../../shared/auth/useSignInWhenSignedOut';
import { diffCvVersions } from '../../shared/cvDiff';
import { keepOnRefresh } from '../../shared/version/appVersion';
import { useAppCvs } from './appCvs';
import { useCloudEditor } from './cloudStore';
import { ChangesPanel } from './components/ChangesPanel';
import { EditorPage } from './EditorPage';
import { highlightCvFields, isRemovedListEntry } from './fieldTarget';
import { startLiveSync } from './liveSync';
import { describeRemoteChanges } from './mergeCv';
import { useEditorStore } from './store';
import { useCloudSteps } from './useSteps';
import { useCvChanges } from './useCvChanges';

const CHANGES_OPEN_KEY = 'jmac:editor:changesOpen';

function readInitialChangesOpen(): boolean {
  if (typeof window === 'undefined') {
    return false;
  }
  // Below 1280 px the panel folds under the Changes button so it never covers the form on load.
  if (window.innerWidth < 1280) {
    return false;
  }
  try {
    return localStorage.getItem(CHANGES_OPEN_KEY) === '1';
  } catch {
    // Ignore blocked storage.
  }
  return false;
}

/** The offer the CV was made for, when there is one and it still exists (the same cache as the offer's page). */
function useSourceOffer(cvId: string) {
  const id = useAppCvs().data?.find((cv) => cv.id === cvId)?.sourceOfferId ?? null;
  return useQuery({
    queryKey: ['offers', 'detail', id],
    enabled: id !== null,
    queryFn: () =>
      unwrapWithETag(api.GET('/api/v1/offers/{id}', { params: { path: { id: id ?? '' } } })),
  }).data?.data;
}

/**
 * Editor of a CV stored in the account. A save that meets newer changes made elsewhere (412) lets the
 * user keep theirs as a new version or load the latest.
 */
export function CloudEditorPage({ cvId }: { cvId: string }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const navigate = useNavigate();
  // Until this CV is opened, the store may still describe the previously opened one.
  const phase = useCloudEditor((s) => (s.cvId === cvId ? s.phase : 'loading'));
  const error = useCloudEditor((s) => s.error);
  const name = useCloudEditor((s) => s.name);
  const dirty = useCloudEditor((s) => s.dirty);
  const saving = useCloudEditor((s) => s.saving);
  const conflict = useCloudEditor((s) => s.conflict);
  const draftRestored = useCloudEditor((s) => s.draftRestored);
  const saved = useCloudEditor((s) => s.saved);
  const currentCv = useEditorStore((s) => s.cv);
  const sourceOffer = useSourceOffer(cvId);
  const { open, setName, syncDraft } = useCloudEditor.getState();

  const [changesOpen, setChangesOpen] = useState(readInitialChangesOpen);
  const changesButtonRef = useRef<HTMLButtonElement>(null);
  const changesOpenRef = useRef(changesOpen);
  useEffect(() => {
    changesOpenRef.current = changesOpen;
  }, [changesOpen]);
  const [unseenChanges, setUnseenChanges] = useState(0);
  const [restoringVersion, setRestoringVersion] = useState<number | null>(null);

  const toggleChanges = useCallback(() => {
    setChangesOpen((prev) => {
      const next = !prev;
      if (next) {
        setUnseenChanges(0);
      }
      if (typeof window !== 'undefined' && window.innerWidth >= 1280) {
        try {
          localStorage.setItem(CHANGES_OPEN_KEY, next ? '1' : '0');
        } catch {
          // Ignore blocked storage.
        }
      }
      return next;
    });
  }, []);

  const closeChanges = useCallback((returnFocus = false) => {
    setChangesOpen(false);
    if (typeof window !== 'undefined' && window.innerWidth >= 1280) {
      try {
        localStorage.setItem(CHANGES_OPEN_KEY, '0');
      } catch {
        // Ignore blocked storage.
      }
    }
    if (returnFocus) {
      changesButtonRef.current?.focus();
    }
  }, []);

  const cvChanges = useCvChanges(cvId, saved.versionNo, phase === 'ready' && changesOpen);
  // Unsaved edits stay in the draft, so the editor can go to the sign-in page when the session ends.
  useSignInWhenSignedOut();

  useEffect(() => {
    void open(cvId);
  }, [open, cvId]);

  useEffect(() => {
    if (draftRestored) {
      useEditorStore.getState().showToast(t('cloud.draftRestored'));
    }
  }, [draftRestored, t]);

  // Unsaved changes are checked and kept as a draft shortly after each edit (the CV may hold a photo).
  useEffect(() => {
    if (phase !== 'ready') {
      return;
    }

    let timer: ReturnType<typeof setTimeout> | undefined;
    const schedule = () => {
      clearTimeout(timer);
      timer = setTimeout(() => void syncDraft(), 300);
    };
    const unsubscribe = useEditorStore.subscribe((state, previous) => {
      if (
        state.cv !== previous.cv &&
        state.source === `cloud:${cvId}` &&
        !useCloudEditor.getState().applyingRemote
      ) {
        useCloudEditor.setState({ dirty: true });
        schedule();
      }
    });
    const unsubscribeName = useCloudEditor.subscribe((state, previous) => {
      if (state.name !== previous.name && !state.applyingRemote) {
        schedule();
      }
    });
    return () => {
      clearTimeout(timer);
      unsubscribe();
      unsubscribeName();
      void syncDraft();
    };
  }, [phase, cvId, syncDraft]);

  useEffect(() => keepOnRefresh(syncDraft), [syncDraft]);

  // Shows what was saved elsewhere since; also asked by an undo that met a newer change.
  const checkElsewhere = useCallback(
    async (signal?: AbortSignal) => {
      const result = await useCloudEditor.getState().checkRemote(signal);
      if (result.outcome === 'updated') {
        void client.invalidateQueries({ queryKey: ['cvs'] });
        const translate = (key: string, vars?: Record<string, string | number>) =>
          vars ? t(key, vars) : t(key);
        const diffs = diffCvVersions(
          toDocument(result.before.cv) as unknown as Record<string, unknown>,
          toDocument(result.after.cv) as unknown as Record<string, unknown>,
          translate,
        );
        highlightCvFields(
          diffs
            .filter((change) => !isRemovedListEntry(change.kind, change.path))
            .map((change) => change.path),
        );
        if (!changesOpenRef.current) {
          setUnseenChanges((count) => count + Math.max(1, diffs.length));
        }
        const message = describeRemoteChanges(result.before, result.after, translate);
        useEditorStore.getState().showToast(message);
      }

      return result.outcome;
    },
    [client, t],
  );

  // Poll for versions saved elsewhere (e.g. an MCP client or another window) while visible.
  useEffect(() => {
    if (phase !== 'ready') {
      return;
    }

    return startLiveSync(checkElsewhere);
  }, [phase, checkElsewhere]);

  const steps = useCloudSteps(cvId, checkElsewhere);
  const restoreVersion = useCallback(
    async (versionNo: number) => {
      if (useCloudEditor.getState().dirty && !window.confirm(t('changes.restoreConfirm'))) {
        return;
      }

      setRestoringVersion(versionNo);
      try {
        const result = await useCloudEditor.getState().restoreVersion(versionNo);
        if (result.ok) {
          void client.invalidateQueries({ queryKey: ['cvs'] });
        }
        if (result.stale) {
          return;
        }
        const { showToast } = useEditorStore.getState();
        if (result.ok) {
          showToast(t('versions.restored', { n: versionNo, m: result.versionNo }));
        } else if (!result.conflict && result.error !== null) {
          showToast(t(errorKey(result.error), { defaultValue: t('error.unknown') }));
        }
      } finally {
        setRestoringVersion(null);
      }
    },
    [client, t],
  );

  // Unsaved edits are kept as a draft when the user leaves. Only when this browser cannot store it, ask first.
  useBlocker({
    shouldBlockFn: async ({ current, next }) =>
      current.pathname !== next.pathname &&
      !(await syncDraft()) &&
      !window.confirm(t('cloud.leave')),
    enableBeforeUnload: false,
  });

  const save = useCallback(
    async (overwrite = false) => {
      const result = await useCloudEditor
        .getState()
        .save({ overwrite, fallbackName: t('cvs.newName') });
      const { showToast } = useEditorStore.getState();
      if (result.ok) {
        void client.invalidateQueries({ queryKey: ['cvs'] });
      }

      // The editor may show another CV by now: its messages are not about that CV.
      if (result.stale) {
        return;
      }

      if (result.ok) {
        showToast(t('cloud.savedVersion', { n: result.versionNo }));
      } else if (!result.conflict && result.error !== null) {
        showToast(t(errorKey(result.error), { defaultValue: t('error.unknown') }));
      }
    },
    [client, t],
  );

  if (phase === 'failed') {
    return (
      <div className="px-4 py-16">
        <main className="mx-auto max-w-md rounded-xl border border-slate-200 bg-white p-8">
          <h1 className="text-xl font-semibold">{t('cloud.loadFailed')}</h1>
          <p role="alert" className="mt-2 text-slate-700">
            {t(errorKey(error), { defaultValue: t('error.unknown') })}
          </p>
          <div className="mt-6 flex gap-3">
            <button
              type="button"
              className="rounded-md border border-slate-300 px-3 py-1.5 hover:bg-slate-100"
              onClick={() => void open(cvId)}
            >
              {t('cvs.retry')}
            </button>
            <Link to="/cvs" className="rounded-md px-3 py-1.5 text-blue-700 underline">
              {t('cloud.back')}
            </Link>
          </div>
        </main>
      </div>
    );
  }

  if (phase === 'loading') {
    return <div className="cvmaker" aria-busy="true" />;
  }

  const status = saving ? t('cloud.saving') : dirty ? t('cloud.unsaved') : t('cloud.saved');

  return (
    <>
      <EditorPage
        cloud={{
          onSave: () => void save(),
          steps,
          menu: [
            {
              key: 'cvs',
              label: `← ${t('cloud.back')}`,
              onSelect: () => void navigate({ to: '/cvs' }),
            },
          ],
          toolbar: (
            <>
              {sourceOffer && (
                <Link
                  to="/offers/$offerId"
                  params={{ offerId: sourceOffer.id }}
                  className="btn ghost"
                  title={`${sourceOffer.title} — ${sourceOffer.company}`}
                >
                  ← {t('cloud.backToOffer')}
                </Link>
              )}
              <input
                className="cloud-name"
                aria-label={t('cloud.name')}
                value={name}
                maxLength={200}
                onChange={(event) => {
                  setName(event.target.value);
                }}
              />
              <span className="cloud-status" role="status">
                {status}
              </span>
              <button type="button" className="btn" disabled={saving} onClick={() => void save()}>
                {t('cloud.save')}
              </button>
              <button
                ref={changesButtonRef}
                type="button"
                className={`btn ghost${changesOpen ? ' active' : ''}`}
                aria-expanded={changesOpen}
                aria-controls="changes-panel"
                onClick={toggleChanges}
              >
                {t('changes.button')}
                {unseenChanges > 0 && <span className="badge">{unseenChanges}</span>}
              </button>
            </>
          ),
          sidePanel: changesOpen ? (
            <ChangesPanel
              currentVersionNo={saved.versionNo}
              savedCv={saved.cv}
              savedName={saved.name}
              currentCv={currentCv}
              currentName={name}
              dirty={dirty}
              groups={cvChanges.groups}
              remaining={cvChanges.remaining}
              loadingList={cvChanges.loadingList}
              error={cvChanges.error}
              restoringVersion={restoringVersion}
              onLoadOlder={cvChanges.loadOlder}
              onRetry={cvChanges.refresh}
              onRestore={(versionNo) => void restoreVersion(versionNo)}
              onClose={closeChanges}
            />
          ) : undefined,
        }}
      />
      {conflict && (
        <div
          role="alertdialog"
          aria-labelledby="conflict-text"
          className="fixed inset-x-4 bottom-4 z-50 mx-auto max-w-2xl rounded-xl border border-amber-300 bg-amber-50 p-4 text-slate-900 shadow-lg"
        >
          <p id="conflict-text">{t('cloud.conflict')}</p>
          <div className="mt-3 flex flex-wrap gap-3">
            <button
              type="button"
              className="rounded-md bg-blue-700 px-3 py-1.5 font-semibold text-white hover:bg-blue-800"
              onClick={() => void save(true)}
            >
              {t('cloud.conflictOverwrite')}
            </button>
            <button
              type="button"
              className="rounded-md border border-slate-300 bg-white px-3 py-1.5 hover:bg-slate-100"
              onClick={() => void open(cvId, { useDraft: false })}
            >
              {t('cloud.conflictReload')}
            </button>
          </div>
        </div>
      )}
    </>
  );
}

/** Route component of /editor/$cvId: a new instance per CV, so switching CVs starts clean. */
export function CloudEditorRoute() {
  const { cvId } = useParams({ strict: false });
  return cvId ? <CloudEditorPage key={cvId} cvId={cvId} /> : null;
}
