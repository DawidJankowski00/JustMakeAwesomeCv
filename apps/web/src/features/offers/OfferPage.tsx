import { Link, useNavigate, useParams } from '@tanstack/react-router';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from '../../shared/api';
import {
  useChangeStage,
  useDeleteOffer,
  useOffer,
  useStages,
  useTimeline,
  useUpdateOffer,
  type OfferDetails,
  type StageId,
} from './api';
import { FilesPanel } from './FilesPanel';
import { StageBadge } from './components';
import {
  buttonClass,
  inputClass,
  primaryClass,
  useDateFormat,
  useSalary,
  useStageLabel,
} from './hooks';
import { OfferCvCard } from './OfferCvCard';
import { OfferForm } from './OfferForm';
import { formToRequest, offerToForm } from './offerFormValues';

function StageCard({ offer }: { offer: OfferDetails }) {
  const { t } = useTranslation();
  const stages = useStages();
  const stageLabel = useStageLabel(stages.data);
  const changeStage = useChangeStage();
  // The chosen stage until it is applied; afterwards the select follows the offer again.
  const [choice, setChoice] = useState<StageId | null>(null);
  const stage = choice ?? offer.stage;
  const [note, setNote] = useState('');
  const [message, setMessage] = useState('');
  const stageId = useId();
  const noteId = useId();

  return (
    <section
      aria-labelledby="stage-title"
      className="rounded-xl border border-slate-200 bg-white p-6"
    >
      <h2 id="stage-title" className="text-xl font-semibold">
        {t('offer.stageTitle')}
      </h2>
      <div className="mt-2">
        <StageBadge
          stage={stages.data?.find((s) => s.id === offer.stage)}
          label={stageLabel(offer.stage)}
        />
      </div>
      <form
        className="mt-4 grid gap-3"
        onSubmit={(event) => {
          event.preventDefault();
          changeStage.mutate(
            { id: offer.id, stage, note },
            {
              onSuccess: () => {
                setNote('');
                setChoice(null);
                setMessage(
                  t('offers.stageChanged', { title: offer.title, stage: stageLabel(stage) }),
                );
              },
              onError: (error) => {
                setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
              },
            },
          );
        }}
      >
        <div>
          <label htmlFor={stageId} className="text-sm font-medium">
            {t('offer.field.stage')}
          </label>
          <select
            id={stageId}
            className={inputClass}
            value={stage}
            onChange={(event) => {
              setChoice(event.target.value as StageId);
            }}
          >
            {stages.data?.map((s) => (
              <option key={s.id} value={s.id}>
                {stageLabel(s.id)}
              </option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor={noteId} className="text-sm font-medium">
            {t('offer.stageNote')}
          </label>
          <input
            id={noteId}
            className={inputClass}
            value={note}
            maxLength={1000}
            onChange={(event) => {
              setNote(event.target.value);
            }}
          />
        </div>
        <button
          type="submit"
          className={buttonClass}
          disabled={changeStage.isPending || stage === offer.stage}
        >
          {t('offer.changeStage')}
        </button>
        <p role="status" className={message ? 'text-sm text-slate-700' : 'sr-only'}>
          {message}
        </p>
      </form>
    </section>
  );
}

function Timeline({ offerId }: { offerId: string }) {
  const { t, i18n } = useTranslation();
  const timeline = useTimeline(offerId);
  const stages = useStages();
  const stageLabel = useStageLabel(stages.data);
  const format = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

  return (
    <section
      aria-labelledby="timeline-title"
      className="rounded-xl border border-slate-200 bg-white p-6"
    >
      <h2 id="timeline-title" className="text-xl font-semibold">
        {t('timeline.title')}
      </h2>
      <ol className="mt-3 space-y-3">
        {[...(timeline.data ?? [])].reverse().map((entry) => (
          <li key={entry.id} className="border-l-2 border-slate-200 pl-3">
            <p className="font-medium">
              {entry.fromStage
                ? t('timeline.moved', {
                    from: stageLabel(entry.fromStage),
                    to: stageLabel(entry.toStage),
                  })
                : t('timeline.added', { to: stageLabel(entry.toStage) })}
            </p>
            <p className="text-sm text-slate-600">{format.format(new Date(entry.changedAt))}</p>
            {entry.note && <p className="text-sm">{entry.note}</p>}
          </li>
        ))}
      </ol>
    </section>
  );
}

function EditCard({ offer, etag }: { offer: OfferDetails; etag: string | null }) {
  const { t } = useTranslation();
  const update = useUpdateOffer(offer.id);
  const [form, setForm] = useState(() => offerToForm(offer));
  const [error, setError] = useState('');
  const [saved, setSaved] = useState(false);
  const [conflict, setConflict] = useState(false);

  return (
    <section
      aria-labelledby="details-title"
      className="rounded-xl border border-slate-200 bg-white p-6"
    >
      <h2 id="details-title" className="mb-4 text-xl font-semibold">
        {t('offer.details')}
      </h2>
      {conflict && (
        <div role="alert" className="mb-4 rounded-md bg-amber-50 p-3 text-amber-900">
          {t('offer.conflict')}{' '}
          <button
            type="button"
            className="font-medium underline"
            onClick={() => {
              window.location.reload();
            }}
          >
            {t('offer.reload')}
          </button>
        </div>
      )}
      <OfferForm
        value={form}
        onChange={(value) => {
          setSaved(false);
          setForm(value);
        }}
        onSubmit={() => {
          if (!form.title.trim() || !form.company.trim()) {
            setError(t('offer.required'));
            return;
          }

          setError('');
          update.mutate(
            { body: formToRequest(form, offer), etag },
            {
              onSuccess: () => {
                setSaved(true);
              },
              onError: (failure) => {
                if (failure instanceof ApiError && failure.status === 412) {
                  setConflict(true);
                } else {
                  setError(t(errorKey(failure), { defaultValue: t('error.unknown') }));
                }
              },
            },
          );
        }}
        submitLabel={t('offer.save')}
        busy={update.isPending}
        error={error}
      />
      <p role="status" className={saved ? 'mt-3 text-sm text-emerald-800' : 'sr-only'}>
        {saved ? t('offer.saved') : ''}
      </p>
    </section>
  );
}

/** One offer: details, stage, timeline and files. */
export function OfferPage({ offerId }: { offerId: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const offer = useOffer(offerId);
  const remove = useDeleteOffer();
  const [deleteError, setDeleteError] = useState('');
  const salary = useSalary();
  const dates = useDateFormat();

  if (offer.isPending) {
    return <p aria-busy="true">{t('cvs.loading')}</p>;
  }

  if (offer.isError) {
    return (
      <div role="alert" className="rounded-md bg-red-50 p-4 text-red-800">
        <p>{t(errorKey(offer.error), { defaultValue: t('error.unknown') })}</p>
        <Link to="/offers" className="mt-3 inline-block underline">
          {t('offer.back')}
        </Link>
      </div>
    );
  }

  const { data: details, etag } = offer.data;
  const facts = [
    details.location,
    t(`workMode.${details.workMode}`),
    salary(details),
    details.appliedAt ? dates.format(new Date(details.appliedAt)) : null,
  ].filter(Boolean);

  return (
    <>
      <Link to="/offers" className="text-sm text-blue-700 underline">
        ← {t('offer.back')}
      </Link>
      <div className="mb-6 mt-2 flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="text-3xl font-bold">{details.title}</h1>
          <p className="mt-1 text-lg text-slate-700">{details.company}</p>
          <p className="mt-1 text-sm text-slate-600">{facts.join(' · ')}</p>
          {details.sourceUrl && (
            <a
              href={details.sourceUrl}
              target="_blank"
              rel="noopener noreferrer"
              className="mt-2 inline-block text-sm text-blue-700 underline"
            >
              {t('offer.openSource')} ({t(`source.${details.source}`)})
            </a>
          )}
        </div>
        <div className="flex flex-wrap gap-2">
          <Link
            to="/offers/$offerId/tailor"
            params={{ offerId: details.id }}
            className={primaryClass}
          >
            {t('tailor.open')}
          </Link>
          <button
            type="button"
            className={`${buttonClass} text-red-700`}
            disabled={remove.isPending}
            onClick={() => {
              if (window.confirm(t('offer.confirmDelete', { title: details.title }))) {
                remove.mutate(details.id, {
                  onSuccess: () => void navigate({ to: '/offers' }),
                  onError: (error) => {
                    setDeleteError(t(errorKey(error), { defaultValue: t('error.unknown') }));
                  },
                });
              }
            }}
          >
            {t('offer.delete')}
          </button>
        </div>
      </div>
      {deleteError && (
        <p role="alert" className="mb-6 rounded-md bg-red-50 p-3 text-red-800">
          {deleteError}
        </p>
      )}
      <div className="grid gap-6 lg:grid-cols-[1fr_22rem]">
        <div className="grid min-w-0 gap-6">
          <EditCard offer={details} etag={etag} />
          <FilesPanel offerId={details.id} folders={details.folders} />
        </div>
        <div className="grid content-start gap-6">
          <StageCard offer={details} />
          <OfferCvCard offer={details} etag={etag} />
          <Timeline offerId={details.id} />
        </div>
      </div>
    </>
  );
}

/** Route component of /offers/$offerId. */
export function OfferRoute() {
  const { offerId } = useParams({ strict: false });
  return offerId ? <OfferPage key={offerId} offerId={offerId} /> : null;
}
