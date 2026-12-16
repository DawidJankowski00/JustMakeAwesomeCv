import { Link, useNavigate, useParams } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { FoldCard } from '../../shared/ui/FoldCard';
import { MoreMenu } from '../../shared/ui/MoreMenu';
import { useDeleteOffer, useOffer, useStages, useTimeline } from './api';
import { FilesPanel } from './FilesPanel';
import { DetailsCard } from './DetailsCard';
import { useDateFormat, useSalary, useStageLabel } from './hooks';
import { NextStepCard } from './NextStepCard';
import { OfferCvCard } from './OfferCvCard';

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
    <FoldCard store="offers" id="timeline" title={t('timeline.title')}>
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
    </FoldCard>
  );
}

/** One offer: the next step, its details to read and its CV; files and history are folded. */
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
        <MoreMenu
          label={t('offer.more')}
          align="right"
          entries={[
            {
              key: 'delete',
              label: t('offer.delete'),
              danger: true,
              onSelect: () => {
                if (
                  !remove.isPending &&
                  window.confirm(t('offer.confirmDelete', { title: details.title }))
                ) {
                  remove.mutate(details.id, {
                    // The offer is gone: its unsaved changes are not asked about.
                    onSuccess: () => void navigate({ to: '/offers', ignoreBlocker: true }),
                    onError: (error) => {
                      setDeleteError(t(errorKey(error), { defaultValue: t('error.unknown') }));
                    },
                  });
                }
              },
            },
          ]}
        />
      </div>
      {deleteError && (
        <p role="alert" className="mb-6 rounded-md bg-red-50 p-3 text-red-800">
          {deleteError}
        </p>
      )}
      <NextStepCard offer={details} />
      <div className="grid gap-6 lg:grid-cols-[1fr_22rem]">
        <div className="grid min-w-0 content-start gap-6">
          <DetailsCard offer={details} etag={etag} />
          <FilesPanel offerId={details.id} folders={details.folders} />
          <Timeline offerId={details.id} />
        </div>
        <div className="grid content-start gap-6">
          <OfferCvCard offer={details} etag={etag} />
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
