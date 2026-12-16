import { useBlocker } from '@tanstack/react-router';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from '../../shared/api';
import { useUpdateOffer, type OfferDetails } from './api';
import { buttonClass } from './hooks';
import { OfferForm } from './OfferForm';
import { formToRequest, offerToForm } from './offerFormValues';

/** Longer descriptions show only their beginning until the user asks for the rest. */
const LONG_DESCRIPTION = 900;

/** The details as text; the header of the page has the place, the work mode, the salary and the date. */
function Facts({ offer }: { offer: OfferDetails }) {
  const { t } = useTranslation();
  const [whole, setWhole] = useState(false);
  const description = offer.descriptionText ?? '';
  const long = description.length > LONG_DESCRIPTION;
  const facts = [
    { label: t('offer.field.seniority'), value: offer.seniority },
    { label: t('offer.field.contractTypes'), value: offer.contractTypes },
    {
      label: t('offer.field.cvLanguage'),
      value: offer.cvLanguage && t(`cvs.lang.${offer.cvLanguage}`),
    },
  ].filter(({ value }) => Boolean(value));

  if (facts.length === 0 && !offer.notes && !description) {
    return <p className="text-slate-600">{t('offer.noDetails')}</p>;
  }

  return (
    <div className="grid gap-4">
      {facts.length > 0 && (
        <dl className="flex flex-wrap gap-x-8 gap-y-3">
          {facts.map(({ label, value }) => (
            <div key={label}>
              <dt className="text-sm text-slate-600">{label}</dt>
              <dd className="break-words">{value}</dd>
            </div>
          ))}
        </dl>
      )}
      {offer.notes && (
        <div className="min-w-0">
          <h3 className="text-sm font-medium">{t('offer.field.notes')}</h3>
          <p className="mt-1 whitespace-pre-line break-words">{offer.notes}</p>
        </div>
      )}
      {description && (
        <div className="min-w-0">
          <h3 className="text-sm font-medium">{t('offer.field.description')}</h3>
          <p className="mt-1 whitespace-pre-line break-words">
            {long && !whole ? `${description.slice(0, LONG_DESCRIPTION).trimEnd()}…` : description}
          </p>
          {long && (
            <button
              type="button"
              className={`${buttonClass} mt-2`}
              aria-expanded={whole}
              onClick={() => {
                setWhole(!whole);
              }}
            >
              {t(whole ? 'offer.lessDescription' : 'offer.wholeDescription')}
            </button>
          )}
        </div>
      )}
    </div>
  );
}

function EditForm({
  offer,
  etag,
  onSaved,
  onCancel,
}: {
  offer: OfferDetails;
  etag: string | null;
  onSaved: () => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const update = useUpdateOffer(offer.id);
  const root = useRef<HTMLDivElement>(null);
  const [initial] = useState(() => offerToForm(offer));
  const [form, setForm] = useState(initial);
  const [error, setError] = useState('');
  const [conflict, setConflict] = useState(false);
  const dirty = JSON.stringify(form) !== JSON.stringify(initial);

  useEffect(() => {
    root.current?.querySelector('input')?.focus();
  }, []);

  useBlocker({
    shouldBlockFn: ({ current, next }) =>
      dirty && current.pathname !== next.pathname && !window.confirm(t('offer.leave')),
    enableBeforeUnload: dirty,
  });

  return (
    <div ref={root}>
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
        onChange={setForm}
        onSubmit={() => {
          if (!form.title.trim() || !form.company.trim()) {
            setError(t('offer.required'));
            return;
          }

          setError('');
          update.mutate(
            { body: formToRequest(form, offer), etag },
            {
              onSuccess: onSaved,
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
        onCancel={() => {
          if (!dirty || window.confirm(t('offer.leave'))) {
            onCancel();
          }
        }}
        submitLabel={t('offer.save')}
        busy={update.isPending}
        error={error}
      />
    </div>
  );
}

/** What is known about the offer, to read; the fields open with Edit. */
export function DetailsCard({ offer, etag }: { offer: OfferDetails; etag: string | null }) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState(false);
  const [saved, setSaved] = useState(false);
  const edit = useRef<HTMLButtonElement>(null);
  const wasEditing = useRef(false);

  // The form is gone: the focus goes back to the button that opened it.
  useEffect(() => {
    if (wasEditing.current && !editing) {
      edit.current?.focus();
    }

    wasEditing.current = editing;
  }, [editing]);

  return (
    <section
      aria-labelledby="details-title"
      className="rounded-xl border border-slate-200 bg-white p-6"
    >
      <div className="mb-4 flex items-center justify-between gap-4">
        <h2 id="details-title" className="text-xl font-semibold">
          {t('offer.details')}
        </h2>
        {!editing && (
          <button
            ref={edit}
            type="button"
            className={buttonClass}
            onClick={() => {
              setSaved(false);
              setEditing(true);
            }}
          >
            {t('offer.edit')}
          </button>
        )}
      </div>
      {editing ? (
        <EditForm
          offer={offer}
          etag={etag}
          onSaved={() => {
            setSaved(true);
            setEditing(false);
          }}
          onCancel={() => {
            setEditing(false);
          }}
        />
      ) : (
        <Facts offer={offer} />
      )}
      <p role="status" className={saved ? 'mt-3 text-sm text-emerald-800' : 'sr-only'}>
        {saved ? t('offer.saved') : ''}
      </p>
    </section>
  );
}
