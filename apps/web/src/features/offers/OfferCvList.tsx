import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import type { CvSummary } from './api';
import { buttonClass } from './hooks';

/** The CVs made for the offer: edit one in the creator, use it for the offer or delete it. */
export function OfferCvList({
  cvs,
  chosenId,
  busy,
  onUse,
  onDelete,
}: {
  cvs: CvSummary[];
  /** The CV the offer goes with, in any version. */
  chosenId: string | null;
  busy: boolean;
  onUse: (cv: CvSummary) => void;
  onDelete: (cv: CvSummary) => void;
}) {
  const { t, i18n } = useTranslation();
  const date = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

  return (
    <>
      <h3 id="offer-cvs-title" className="mt-5 text-sm font-semibold">
        {t('offerCv.madeFor')}
      </h3>
      <ul aria-labelledby="offer-cvs-title" className="mt-2 grid gap-3">
        {cvs.map((cv) => (
          <li key={cv.id} className="rounded-lg border border-slate-200 p-3">
            <p className="font-medium break-words">{cv.name}</p>
            <p className="mt-1 text-sm text-slate-600">
              {[
                ...(cv.generatedByAi ? [t('offerCv.generated')] : []),
                cv.language.toUpperCase(),
                date.format(new Date(cv.createdAt)),
                ...(cv.id === chosenId ? [t('offerCv.isChosen')] : []),
              ].join(' · ')}
            </p>
            <div className="mt-2 flex flex-wrap gap-2">
              <Link
                to="/editor/$cvId"
                params={{ cvId: cv.id }}
                className={buttonClass}
                aria-label={`${t('offerCv.edit')}: ${cv.name}`}
              >
                {t('offerCv.edit')}
              </Link>
              {cv.id !== chosenId && (
                <button
                  type="button"
                  className={buttonClass}
                  disabled={busy}
                  aria-label={`${t('offerCv.useForOffer')}: ${cv.name}`}
                  onClick={() => {
                    onUse(cv);
                  }}
                >
                  {t('offerCv.useForOffer')}
                </button>
              )}
              <button
                type="button"
                className={`${buttonClass} text-red-700`}
                disabled={busy}
                aria-label={`${t('cvs.delete')}: ${cv.name}`}
                onClick={() => {
                  onDelete(cv);
                }}
              >
                {t('cvs.delete')}
              </button>
            </div>
          </li>
        ))}
      </ul>
    </>
  );
}
