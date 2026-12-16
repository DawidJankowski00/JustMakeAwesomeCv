import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import {
  useChangeStage,
  useCompleteReminder,
  useReminders,
  useStages,
  type OfferDetails,
  type StageId,
} from './api';
import { buttonClass, inputClass, useStageLabel } from './hooks';
import { useKeyboardChoice } from './useKeyboardChoice';

/** The stage of the offer. Choosing another one saves it; with a note, or on the keyboard, a button does. */
function StageField({ offer }: { offer: OfferDetails }) {
  const { t } = useTranslation();
  const stages = useStages();
  const stageLabel = useStageLabel(stages.data);
  const changeStage = useChangeStage();
  // The chosen stage until it is saved; afterwards the list follows the offer again.
  const [choice, setChoice] = useState<StageId | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const { listeners, byKeyboard } = useKeyboardChoice();
  const stageId = useId();
  const noteId = useId();
  const stage = choice ?? offer.stage;

  const save = (next: StageId) => {
    setMessage('');
    changeStage.mutate(
      { id: offer.id, stage: next, note: note ?? '' },
      {
        onSuccess: () => {
          setNote(null);
          setChoice(null);
          setMessage(t('offers.stageChanged', { title: offer.title, stage: stageLabel(next) }));
        },
        onError: (error) => {
          setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
        },
      },
    );
  };

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        if (stage !== offer.stage) {
          save(stage);
        }
      }}
    >
      <label htmlFor={stageId} className="text-sm font-medium">
        {t('offer.field.stage')}
      </label>
      <select
        id={stageId}
        className={inputClass}
        value={stage}
        {...listeners}
        onChange={(event) => {
          const next = event.target.value as StageId;
          if (note === null && !byKeyboard()) {
            setChoice(null);
            save(next);
          } else {
            setChoice(next);
          }
        }}
      >
        {stages.data?.map((s) => (
          <option key={s.id} value={s.id}>
            {stageLabel(s.id)}
          </option>
        ))}
      </select>
      {note === null ? (
        <button
          type="button"
          className="mt-2 text-sm text-blue-700 underline"
          onClick={() => {
            setNote('');
          }}
        >
          {t('offer.addStageNote')}
        </button>
      ) : (
        <div className="mt-2">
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
          <p className="mt-1 text-sm text-slate-600">{t('offer.stageNoteHint')}</p>
        </div>
      )}
      {(note !== null || stage !== offer.stage) && (
        <button
          type="submit"
          className={`${buttonClass} mt-2 block`}
          disabled={changeStage.isPending || stage === offer.stage}
        >
          {t('offer.changeStage')}
        </button>
      )}
      <p role="status" className={message ? 'mt-2 text-sm text-slate-700' : 'sr-only'}>
        {message}
      </p>
    </form>
  );
}

/** The reminder that comes first among those not done yet. */
function NextReminder({ offerId }: { offerId: string }) {
  const { t, i18n } = useTranslation();
  const reminders = useReminders(offerId);
  const complete = useCompleteReminder(offerId);
  const [now] = useState(() => Date.now());
  const format = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });
  const next = reminders.data
    ?.filter((reminder) => reminder.doneAt === null)
    .sort((a, b) => Date.parse(a.dueAt) - Date.parse(b.dueAt))[0];
  const overdue = next !== undefined && Date.parse(next.dueAt) < now;

  return (
    <div>
      <h3 className="text-sm font-medium">{t('offer.reminder')}</h3>
      {next ? (
        <>
          <p className="mt-2 break-words">{next.text}</p>
          <p className={`text-sm ${overdue ? 'font-medium text-red-700' : 'text-slate-600'}`}>
            {overdue
              ? t('offer.reminderOverdue', { date: format.format(new Date(next.dueAt)) })
              : format.format(new Date(next.dueAt))}
          </p>
          <button
            type="button"
            className={`${buttonClass} mt-2`}
            disabled={complete.isPending}
            onClick={() => {
              complete.mutate(next.id);
            }}
          >
            {t('offer.reminderDone')}
          </button>
        </>
      ) : (
        reminders.isSuccess && <p className="mt-2 text-slate-600">{t('offer.noReminder')}</p>
      )}
      {(reminders.isError || complete.isError) && (
        <p role="alert" className="mt-2 text-sm text-red-700">
          {t(errorKey(complete.error ?? reminders.error), { defaultValue: t('error.unknown') })}
        </p>
      )}
    </div>
  );
}

/** What waits for the user with this offer: its stage, the next reminder and the CV it goes with. */
export function NextStepCard({ offer }: { offer: OfferDetails }) {
  const { t } = useTranslation();

  return (
    <section
      aria-labelledby="next-title"
      className="mb-6 rounded-xl border border-slate-200 bg-white p-6"
    >
      <h2 id="next-title" className="mb-4 text-xl font-semibold">
        {t('offer.next')}
      </h2>
      <div className="grid gap-6 sm:grid-cols-3">
        <StageField offer={offer} />
        <NextReminder offerId={offer.id} />
        <div>
          <h3 className="text-sm font-medium">{t('offer.nextCv')}</h3>
          <p className="mt-2 break-words">
            {offer.sentCvVersionId === null
              ? t('offerCv.notChosen')
              : (offer.sentCvLabel ?? t('offerCv.unnamed'))}
          </p>
        </div>
      </div>
    </section>
  );
}
