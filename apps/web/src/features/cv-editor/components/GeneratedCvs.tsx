import { Link } from '@tanstack/react-router';
import { useId, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from '../../../shared/api';
import { useAuth } from '../../../shared/auth';
import { openDesktopApp } from '../../../shared/auth/desktopApp';
import type { AppCv } from '../appCvs';
import {
  findUses,
  offerName,
  useAssignToOffer,
  useCvUses,
  useDeleteGeneratedCv,
  useGeneratedCvs,
  useSavedOffers,
} from '../generatedCvs';
import { useEditorStore } from '../store';

/** The CVs made from the profile by AI: load one for editing, assign it to an offer or delete it. */
export function GeneratedCvs({ onLoad }: { onLoad: (cv: AppCv) => void }) {
  const { t } = useTranslation();
  const status = useAuth((s) => s.status);
  const kind = useAuth((s) => s.service?.kind);

  if (status === 'signedIn') {
    return <GeneratedCvList onLoad={onLoad} />;
  }

  if (status === 'loading') {
    return <p className="empty">{t('cvs.loading')}</p>;
  }

  if (status === 'unavailable') {
    return <p className="empty">{t('error.network')}</p>;
  }

  return (
    <div>
      <p className="app-note">{t('aiCvs.signedOut')}</p>
      <Link
        to="/signin"
        search={{ redirect: '/editor?app=generated' }}
        className="btn primary"
        onClick={() => {
          if (kind === 'local') {
            openDesktopApp('/editor?app=generated');
          }
        }}
      >
        {t('aiCvs.signIn')}
      </Link>
    </div>
  );
}

function GeneratedCvList({ onLoad }: { onLoad: (cv: AppCv) => void }) {
  const { t, i18n } = useTranslation();
  const cvs = useGeneratedCvs();
  const offers = useSavedOffers();
  const uses = useCvUses();
  const remove = useDeleteGeneratedCv();
  const { showToast } = useEditorStore.getState();
  const [assigning, setAssigning] = useState<string | null>(null);
  const [checking, setChecking] = useState(false);

  const fail = (error: unknown) => {
    showToast(t(errorKey(error), { defaultValue: t('error.unknown') }));
  };

  const askAndDelete = async (cv: AppCv) => {
    setChecking(true);
    try {
      const chosenIn = await findUses(cv.id);
      const question =
        chosenIn.length > 0
          ? t('aiCvs.confirmDeleteUsed', {
              name: cv.name,
              offers: chosenIn.map(offerName).join(', '),
            })
          : t('cvs.confirmDelete', { name: cv.name });
      if (window.confirm(question)) {
        await remove.mutateAsync(cv.id);
        showToast(t('saved.toastDeleted', { name: cv.name }));
      }
    } catch (error) {
      fail(error);
    } finally {
      setChecking(false);
    }
  };

  /** The offers that go with the CV, else the one it was made for. */
  const offersOf = (cv: AppCv) => {
    const chosenIn = (uses.data ?? []).filter((use) => use.cvId === cv.id);
    if (chosenIn.length > 0) {
      return [t('aiCvs.chosenIn', { offers: chosenIn.map(offerName).join(', ') })];
    }

    const source = offers.data?.find((offer) => offer.id === cv.sourceOfferId);
    return source ? [t('aiCvs.madeFor', { offer: offerName(source) })] : [];
  };

  return (
    <div className="saved-list" aria-busy={cvs.isPending}>
      {cvs.isPending && <p className="empty">{t('cvs.loading')}</p>}
      {cvs.isError && (
        <div role="alert" className="app-alert">
          <p>{t(errorKey(cvs.error), { defaultValue: t('error.unknown') })}</p>
          <button type="button" className="btn small" onClick={() => void cvs.refetch()}>
            {t('cvs.retry')}
          </button>
        </div>
      )}
      {cvs.data?.length === 0 && <p className="empty">{t('aiCvs.empty')}</p>}
      {cvs.data?.map((cv) => (
        <div className="saved-item wraps" key={cv.id}>
          <div className="saved-info">
            <div className="saved-name">{cv.name}</div>
            <div className="saved-meta">
              {[
                cv.language.toUpperCase(),
                new Date(cv.createdAt).toLocaleString(i18n.resolvedLanguage, {
                  dateStyle: 'medium',
                  timeStyle: 'short',
                }),
                ...offersOf(cv),
              ].join(' · ')}
            </div>
          </div>
          <div className="saved-actions">
            <button
              type="button"
              className="btn small primary"
              aria-label={`${t('saved.load')}: ${cv.name}`}
              onClick={() => {
                onLoad(cv);
              }}
            >
              {t('saved.load')}
            </button>
            <button
              type="button"
              className="btn small"
              aria-label={`${t('aiCvs.assign')}: ${cv.name}`}
              aria-expanded={assigning === cv.id}
              onClick={() => {
                setAssigning(assigning === cv.id ? null : cv.id);
              }}
            >
              {t('aiCvs.assign')}
            </button>
            <button
              type="button"
              className="icon-btn del"
              title={t('saved.delete')}
              aria-label={`${t('saved.delete')}: ${cv.name}`}
              disabled={checking}
              onClick={() => void askAndDelete(cv)}
            >
              ✕
            </button>
          </div>
          {assigning === cv.id && (
            <AssignForm
              cv={cv}
              offers={offers}
              onDone={() => {
                setAssigning(null);
              }}
            />
          )}
        </div>
      ))}
    </div>
  );
}

function AssignForm({
  cv,
  offers,
  onDone,
}: {
  cv: AppCv;
  offers: ReturnType<typeof useSavedOffers>;
  onDone: () => void;
}) {
  const { t } = useTranslation();
  const assign = useAssignToOffer();
  const id = useId();
  const [offerId, setOfferId] = useState(cv.sourceOfferId ?? '');
  // The offer the CV was made for may be deleted by now.
  const chosen = offers.data?.find((offer) => offer.id === offerId);

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    if (!chosen) {
      return;
    }

    const offer = offerName(chosen);
    assign.mutate(
      {
        cv,
        offerId: chosen.id,
        mayReplace: (current) =>
          window.confirm(
            t('aiCvs.confirmReplace', {
              offer,
              current: current ?? t('offerCv.unnamed'),
              name: cv.name,
            }),
          ),
      },
      {
        onSuccess: (assigned) => {
          if (assigned) {
            useEditorStore.getState().showToast(t('aiCvs.assigned', { name: cv.name, offer }));
            onDone();
          }
        },
      },
    );
  };

  if (offers.isPending) {
    return <p className="app-note">{t('cvs.loading')}</p>;
  }

  if (offers.isError) {
    return (
      <div role="alert" className="app-alert">
        <p>{t(errorKey(offers.error), { defaultValue: t('error.unknown') })}</p>
        <button type="button" className="btn small" onClick={() => void offers.refetch()}>
          {t('cvs.retry')}
        </button>
      </div>
    );
  }

  if (offers.data.length === 0) {
    return <p className="app-note">{t('aiCvs.noOffers')}</p>;
  }

  return (
    <form className="app-form" onSubmit={submit}>
      <label className="app-field" htmlFor={id}>
        {t('aiCvs.offer')}
      </label>
      <select
        id={id}
        value={chosen?.id ?? ''}
        onChange={(event) => {
          setOfferId(event.target.value);
        }}
      >
        <option value="">{t('aiCvs.chooseOffer')}</option>
        {offers.data.map((offer) => (
          <option key={offer.id} value={offer.id}>
            {offerName(offer)}
          </option>
        ))}
      </select>
      {assign.isError && (
        <p role="alert" className="app-alert">
          {assign.error instanceof ApiError && assign.error.status === 412
            ? t('aiCvs.offerChanged')
            : t(errorKey(assign.error), { defaultValue: t('error.unknown') })}
        </p>
      )}
      <div className="app-actions">
        <button type="button" className="btn small" onClick={onDone}>
          {t('appCv.cancel')}
        </button>
        <button type="submit" className="btn small primary" disabled={!chosen || assign.isPending}>
          {t('aiCvs.assignButton')}
        </button>
      </div>
    </form>
  );
}
