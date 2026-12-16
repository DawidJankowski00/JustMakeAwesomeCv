import { useId, type ReactNode, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { MoreDetails } from '../../shared/ui/MoreDetails';
import { PERIODS, WORK_MODES } from './api';
import { buttonClass, inputClass, primaryClass } from './hooks';
import type { OfferFormValues } from './offerFormValues';

interface OfferFormProps {
  value: OfferFormValues;
  onChange: (value: OfferFormValues) => void;
  onSubmit: () => void;
  submitLabel: string;
  busy: boolean;
  /** More optional fields (e.g. the stage of a new offer). */
  extra?: ReactNode;
  /** Shown next to the submit button (errors). */
  error?: string;
  /** Shows a button that closes the form without saving. */
  onCancel?: () => void;
  /** Folds everything but the link, the position and the company. */
  details?: { open: boolean; filled: number; onToggle: () => void };
}

/** Offer fields shared by "New offer" and the offer details. */
export function OfferForm({
  value,
  onChange,
  onSubmit,
  submitLabel,
  busy,
  extra,
  error,
  onCancel,
  details,
}: OfferFormProps) {
  const { t } = useTranslation();
  const prefix = useId();
  const id = (name: string) => `${prefix}-${name}`;
  const field = (name: keyof OfferFormValues) => ({
    id: id(name),
    name,
    className: inputClass,
    value: value[name],
    onChange: (event: { target: { value: string } }) => {
      onChange({ ...value, [name]: event.target.value });
    },
  });
  const label = (name: string, key: string, required = false) => (
    <label htmlFor={id(name)} className="text-sm font-medium">
      {t(key)}
      {required && <span aria-hidden="true"> *</span>}
    </label>
  );

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    onSubmit();
  };

  const optional = (
    <>
      <div>
        {label('location', 'offer.field.location')}
        <input {...field('location')} maxLength={200} />
      </div>
      <div>
        {label('workMode', 'offer.field.workMode')}
        <select {...field('workMode')}>
          {WORK_MODES.map((mode) => (
            <option key={mode} value={mode}>
              {t(`workMode.${mode}`)}
            </option>
          ))}
        </select>
      </div>
      <div>
        {label('seniority', 'offer.field.seniority')}
        <input {...field('seniority')} maxLength={60} />
      </div>
      <div>
        {label('contractTypes', 'offer.field.contractTypes')}
        <input {...field('contractTypes')} maxLength={200} />
      </div>
      <div className="grid grid-cols-2 gap-3 sm:col-span-2 sm:grid-cols-4">
        <div>
          {label('salaryMin', 'offer.field.salaryMin')}
          <input {...field('salaryMin')} inputMode="numeric" />
        </div>
        <div>
          {label('salaryMax', 'offer.field.salaryMax')}
          <input {...field('salaryMax')} inputMode="numeric" />
        </div>
        <div>
          {label('salaryCurrency', 'offer.field.salaryCurrency')}
          <input {...field('salaryCurrency')} maxLength={3} />
        </div>
        <div>
          {label('salaryPeriod', 'offer.field.salaryPeriod')}
          <select {...field('salaryPeriod')}>
            {PERIODS.map((period) => (
              <option key={period} value={period}>
                {t(`period.${period}`)}
              </option>
            ))}
          </select>
        </div>
      </div>
      <div>
        {label('cvLanguage', 'offer.field.cvLanguage')}
        <select {...field('cvLanguage')}>
          <option value="">{t('offer.field.none')}</option>
          <option value="pl">{t('cvs.lang.pl')}</option>
          <option value="en">{t('cvs.lang.en')}</option>
        </select>
      </div>
      {extra}
      <div className="sm:col-span-2">
        {label('description', 'offer.field.description')}
        <textarea {...field('description')} rows={8} maxLength={60000} />
      </div>
      <div className="sm:col-span-2">
        {label('notes', 'offer.field.notes')}
        <textarea {...field('notes')} rows={4} maxLength={20000} />
      </div>
    </>
  );

  return (
    <form className="grid gap-4 sm:grid-cols-2" onSubmit={submit} noValidate>
      <div className="sm:col-span-2">
        {label('url', 'offer.field.url')}
        <input {...field('url')} type="url" inputMode="url" autoComplete="off" maxLength={2048} />
      </div>
      <div>
        {label('title', 'offer.field.title', true)}
        <input {...field('title')} required maxLength={300} />
      </div>
      <div>
        {label('company', 'offer.field.company', true)}
        <input {...field('company')} required maxLength={200} />
      </div>
      {details ? <MoreDetails {...details}>{optional}</MoreDetails> : optional}
      <div className="flex flex-wrap items-center gap-4 sm:col-span-2">
        <button type="submit" className={primaryClass} disabled={busy}>
          {submitLabel}
        </button>
        {onCancel && (
          <button type="button" className={buttonClass} onClick={onCancel}>
            {t('offer.cancel')}
          </button>
        )}
        {error && (
          <p role="alert" className="text-red-700">
            {error}
          </p>
        )}
      </div>
    </form>
  );
}
