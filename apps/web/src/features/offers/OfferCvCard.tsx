import { Link } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from '../../shared/api';
import type { CvSummary, OfferDetails } from './api';
import { useAddCvPdf, useCvPdfState, useSetOfferCv, type CvChoice } from './cvChoice';
import { CvSelect } from './CvSelect';
import { buttonClass, primaryClass } from './hooks';
import { OfferCvList } from './OfferCvList';
import { cvsOfOffer, useChosenCv, useDeleteOfferCv, useFreshCvs } from './offerCvs';
import { useKeyboardChoice } from './useKeyboardChoice';

/** The saved CV the offer goes with and its PDF in the CV folder. */
export function OfferCvCard({ offer, etag }: { offer: OfferDetails; etag: string | null }) {
  const { t } = useTranslation();
  const setCv = useSetOfferCv(offer.id);
  const addPdf = useAddCvPdf();
  const pdf = useCvPdfState(offer.id);
  const [choice, setChoice] = useState<CvChoice | null>(null);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const attached = offer.sentCvVersionId !== null;
  const cvs = useFreshCvs();
  const made = cvsOfOffer(cvs.data ?? [], offer.id);
  const chosen = useChosenCv(offer, cvs.data ?? []);
  // The offer keeps the version it was given; a newer one is only offered.
  const newer = chosen && chosen.versionNo < chosen.cv.currentVersionNo ? chosen : null;
  const remove = useDeleteOfferCv();
  const { listeners, byKeyboard } = useKeyboardChoice();
  const busy = setCv.isPending || remove.isPending || pdf?.status === 'pending';

  const save = (next: CvChoice | null) => {
    setMessage('');
    setError('');
    setCv.mutate(
      { choice: next, etag },
      {
        onSuccess: () => {
          setChoice(null);
          setMessage(next ? t('offerCv.saved') : t('offerCv.cleared'));
          // The choice is saved whatever happens to the PDF: it can be asked for again.
          if (next) {
            addPdf.mutate(offer.id);
          }
        },
        onError: (failure) => {
          setError(
            failure instanceof ApiError && failure.status === 412
              ? t('offer.conflict')
              : t(errorKey(failure), { defaultValue: t('error.unknown') }),
          );
        },
      },
    );
  };

  const newest = (cv: CvSummary): CvChoice => ({ cvId: cv.id, versionNo: cv.currentVersionNo });

  const use = (cv: CvSummary) => {
    const current = offer.sentCvLabel ?? t('offerCv.unnamed');
    if (!attached || window.confirm(t('offerCv.confirmReplace', { current, name: cv.name }))) {
      save(newest(cv));
    }
  };

  const askAndDelete = (cv: CvSummary) => {
    const question = chosen?.cv.id === cv.id ? 'offerCv.confirmDeleteChosen' : 'cvs.confirmDelete';
    if (!window.confirm(t(question, { name: cv.name }))) {
      return;
    }

    setMessage('');
    setError('');
    remove.mutate(cv.id, {
      onSuccess: () => {
        setMessage(t('cvs.deleted'));
      },
      onError: (failure) => {
        setError(t(errorKey(failure), { defaultValue: t('error.unknown') }));
      },
    });
  };

  return (
    <section
      aria-labelledby="offer-cv-title"
      className="rounded-xl border border-slate-200 bg-white p-6"
    >
      <h2 id="offer-cv-title" className="text-xl font-semibold">
        {t('offerCv.title')}
      </h2>
      <p className="mt-2 break-words">
        {attached ? (offer.sentCvLabel ?? t('offerCv.unnamed')) : t('offerCv.notChosen')}
      </p>
      <Link
        to="/offers/$offerId/tailor"
        params={{ offerId: offer.id }}
        className={`${attached ? buttonClass : primaryClass} mt-3 inline-block`}
      >
        {t('tailor.open')}
      </Link>
      {newer && (
        <div className="mt-3 rounded-md bg-amber-50 p-3 text-sm text-slate-900">
          <p>
            {t('offerCv.olderVersion', {
              used: newer.versionNo,
              newest: newer.cv.currentVersionNo,
            })}
          </p>
          <button
            type="button"
            className={`${buttonClass} mt-2`}
            disabled={busy}
            onClick={() => {
              save(newest(newer.cv));
            }}
          >
            {t('offerCv.useNewest', { n: newer.cv.currentVersionNo })}
          </button>
        </div>
      )}
      {made.length > 0 && (
        <OfferCvList
          cvs={made}
          chosenId={chosen?.cv.id ?? null}
          busy={busy}
          onUse={use}
          onDelete={askAndDelete}
        />
      )}
      <form
        className="mt-4 grid gap-3"
        onSubmit={(event) => {
          event.preventDefault();
          if (choice) {
            save(choice);
          }
        }}
      >
        <CvSelect
          label={t('offerCv.choose')}
          empty={t('offerCv.choosePlaceholder')}
          offer={offer}
          value={choice}
          listeners={listeners}
          onChange={(next) => {
            // A choice made on the keyboard waits for the button.
            if (next && !busy && !byKeyboard()) {
              setChoice(null);
              save(next);
            } else {
              setChoice(next);
            }
          }}
        />
        {choice && (
          <button type="submit" className={buttonClass} disabled={busy}>
            {t('offerCv.use')}
          </button>
        )}
      </form>
      {attached && (
        <div className="mt-3 flex flex-wrap gap-2">
          <button
            type="button"
            className={buttonClass}
            disabled={busy}
            onClick={() => {
              setMessage('');
              setError('');
              addPdf.mutate(offer.id);
            }}
          >
            {t('offerCv.makePdf')}
          </button>
          <button
            type="button"
            className={buttonClass}
            disabled={busy}
            onClick={() => {
              save(null);
            }}
          >
            {t('offerCv.clear')}
          </button>
        </div>
      )}
      <p role="status" className={message || attached ? 'mt-3 text-sm text-slate-700' : 'sr-only'}>
        {message} {attached && pdf?.status === 'pending' && t('offerCv.pdfRunning')}
        {attached && pdf?.status === 'success' && t('offerCv.pdfAdded')}
      </p>
      {error && (
        <p role="alert" className="mt-3 text-sm text-red-700">
          {error}
        </p>
      )}
      {attached && pdf?.status === 'error' && (
        <p role="alert" className="mt-3 text-sm text-red-700">
          {t('offerCv.pdfFailed')} {t(errorKey(pdf.error), { defaultValue: t('error.unknown') })}
        </p>
      )}
    </section>
  );
}
