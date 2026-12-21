import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useBlocker, useNavigate, useParams } from '@tanstack/react-router';
import { useCallback, useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { api, errorKey, unwrapWithETag } from '../../shared/api';
import { useSignInWhenSignedOut } from '../../shared/auth/useSignInWhenSignedOut';
import { useAppCvs } from './appCvs';
import { keepOnRefresh } from '../../shared/version/appVersion';
import { useCloudEditor } from './cloudStore';
import { EditorPage } from './EditorPage';
import { startLiveSync } from './liveSync';
import { describeRemoteChanges } from './mergeCv';
import { useEditorStore } from './store';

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
  const sourceOffer = useSourceOffer(cvId);
  const { open, setName, syncDraft } = useCloudEditor.getState();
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

  // Poll for versions saved elsewhere (e.g. an MCP client or another window) while visible.
  useEffect(() => {
    if (phase !== 'ready') {
      return;
    }

    return startLiveSync(async (signal) => {
      const result = await useCloudEditor.getState().checkRemote(signal);
      if (result.outcome === 'updated') {
        void client.invalidateQueries({ queryKey: ['cvs'] });
        const message = describeRemoteChanges(result.before, result.after, (key, vars) =>
          vars ? t(key, vars) : t(key),
        );
        useEditorStore.getState().showToast(message);
      }

      return result.outcome;
    });
  }, [phase, cvId, client, t]);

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
            </>
          ),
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
