import { Link, useNavigate, useSearch } from '@tanstack/react-router';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey, newIdempotencyKey } from '../../shared/api';
import { useFold } from '../../shared/ui/folds';
import { useCreateOffer, useDuplicates, useStages, type StageId } from './api';
import { useAddCvPdf, type CvChoice } from './cvChoice';
import { CvSelect } from './CvSelect';
import { ExtractPanel } from './ExtractPanel';
import { inputClass, useStageLabel } from './hooks';
import { OfferForm } from './OfferForm';
import {
  applyExtraction,
  countOptional,
  emptyOfferForm,
  formToRequest,
  isOptional,
  type OfferFormValues,
} from './offerFormValues';

const DEFAULT_STAGE: StageId = 'Applied';

/** Delays a value, so typing does not send a request per key press. */
function useDebounced<T>(value: T, delayMs: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => {
      setDebounced(value);
    }, delayMs);
    return () => {
      clearTimeout(timer);
    };
  }, [value, delayMs]);
  return debounced;
}

/** Shows saved offers with the same link or a similar title at the same company, while typing. */
function DuplicateWarning({ form }: { form: OfferFormValues }) {
  const { t } = useTranslation();
  // Debounced as a string: a new object on every render would restart the timer for ever.
  const key = useDebounced(
    JSON.stringify({ url: form.url, company: form.company, title: form.title }),
    400,
  );
  const duplicates = useDuplicates(
    JSON.parse(key) as { url: string; company: string; title: string },
  );
  const data = duplicates.data;
  if (!data || (!data.exact && data.similar.length === 0)) {
    return null;
  }

  return (
    <section
      aria-labelledby="duplicates-title"
      role="status"
      className="mb-6 rounded-xl border border-amber-300 bg-amber-50 p-4"
    >
      <h2 id="duplicates-title" className="font-semibold">
        {t('duplicates.title')}
      </h2>
      {data.exact && (
        <p className="mt-2">
          {t('duplicates.exact')}{' '}
          <Link
            to="/offers/$offerId"
            params={{ offerId: data.exact.id }}
            className="font-medium text-blue-700 underline"
          >
            {data.exact.title} — {data.exact.company}
          </Link>
        </p>
      )}
      {data.similar.length > 0 && (
        <>
          <p className="mt-2">{t('duplicates.similar')}</p>
          <ul className="mt-1 list-disc pl-6">
            {data.similar.map(({ offer, titleSimilarity }) => (
              <li key={offer.id}>
                <Link
                  to="/offers/$offerId"
                  params={{ offerId: offer.id }}
                  className="text-blue-700 underline"
                >
                  {offer.title} — {offer.company}
                </Link>{' '}
                <span className="text-sm text-slate-600">
                  ({t('duplicates.similarity', { p: Math.round(titleSimilarity * 100) })})
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

/** A new offer from a link or by hand, with live duplicate detection. */
export function NewOfferPage({ url }: { url?: string | undefined }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const stages = useStages();
  const stageLabel = useStageLabel(stages.data);
  const create = useCreateOffer();
  const addPdf = useAddCvPdf();
  const [form, setForm] = useState(() => emptyOfferForm(url ?? ''));
  const [chosenOpen, chooseOpen] = useFold('offers', 'new-offer-details');
  // Opened to show what came from the offer's text: not the user's choice, so not remembered.
  const [showFilled, setShowFilled] = useState(false);
  const detailsOpen = showFilled || chosenOpen === true;
  const [stage, setStage] = useState<StageId>(DEFAULT_STAGE);
  const [cv, setCv] = useState<CvChoice | null>(null);
  // One key per form content: resending the same offer after a lost response cannot create it twice;
  // any change to the form makes it a new request with a new key.
  const idempotencyKey = useRef<string | null>(null);
  const changeForm = (value: typeof form) => {
    idempotencyKey.current = null;
    setForm(value);
  };
  const [error, setError] = useState('');
  const stageId = useId();
  // The extraction answers later: merge it into the form as it is then, not as it was when sent.
  const latestForm = useRef(form);
  useEffect(() => {
    latestForm.current = form;
  });

  const submit = () => {
    if (!form.title.trim() || !form.company.trim()) {
      setError(t('offer.required'));
      return;
    }

    setError('');
    create.mutate(
      {
        body: {
          ...formToRequest(form),
          stage,
          source: 'Web',
          cvId: cv?.cvId ?? null,
          cvVersionNo: cv?.versionNo ?? null,
        },
        key: (idempotencyKey.current ??= newIdempotencyKey()),
      },
      {
        onSuccess: (offer) => {
          if (offer.sentCvVersionId) {
            // Runs on while the offer opens; its page shows how it went.
            addPdf.mutate(offer.id);
          }

          void navigate({ to: '/offers/$offerId', params: { offerId: offer.id } });
        },
        onError: (failure) => {
          setError(t(errorKey(failure), { defaultValue: t('error.unknown') }));
        },
      },
    );
  };

  return (
    <>
      <Link to="/offers" className="text-sm text-blue-700 underline">
        ← {t('offer.back')}
      </Link>
      <h1 className="mb-6 mt-2 text-3xl font-bold">{t('offers.new')}</h1>
      <ExtractPanel
        url={form.url}
        onExtracted={(extraction, text) => {
          const result = applyExtraction(latestForm.current, extraction, text);
          changeForm(result.form);
          if (result.filled.some(isOptional)) {
            setShowFilled(true);
          }

          return result.filled.length;
        }}
      />
      <DuplicateWarning form={form} />
      <div className="rounded-xl border border-slate-200 bg-white p-6">
        <OfferForm
          value={form}
          onChange={changeForm}
          onSubmit={submit}
          submitLabel={t('offer.create')}
          busy={create.isPending}
          error={error}
          details={{
            open: detailsOpen,
            filled: countOptional(form) + (stage === DEFAULT_STAGE ? 0 : 1) + (cv ? 1 : 0),
            onToggle: () => {
              setShowFilled(false);
              chooseOpen(!detailsOpen);
            },
          }}
          extra={
            <>
              <div>
                <label htmlFor={stageId} className="text-sm font-medium">
                  {t('offer.field.stage')}
                </label>
                <select
                  id={stageId}
                  className={inputClass}
                  value={stage}
                  onChange={(event) => {
                    idempotencyKey.current = null;
                    setStage(event.target.value as StageId);
                  }}
                >
                  {(['Saved', 'Applied'] as const).map((id) => (
                    <option key={id} value={id}>
                      {stageLabel(id)}
                    </option>
                  ))}
                </select>
              </div>
              <CvSelect
                label={t('offerCv.title')}
                empty={t('offerCv.notChosen')}
                offer={{ cvLanguage: form.cvLanguage }}
                value={cv}
                onChange={(value) => {
                  idempotencyKey.current = null;
                  setCv(value);
                }}
              />
            </>
          }
        />
      </div>
    </>
  );
}

/** Route component of /offers/new (`?url=` comes from pasting a link on the offer pages). */
export function NewOfferRoute() {
  const search: { url?: unknown } = useSearch({ strict: false });
  return <NewOfferPage url={typeof search.url === 'string' ? search.url : undefined} />;
}
