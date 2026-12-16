import { useId, type SelectHTMLAttributes } from 'react';
import { useTranslation } from 'react-i18next';
import { useCvChoices } from './api';
import { orderCvChoices, type CvChoice } from './cvChoice';
import { inputClass } from './hooks';

/** A saved CV to choose for an offer. */
export function CvSelect({
  label,
  empty,
  offer,
  value,
  onChange,
  listeners,
}: {
  label: string;
  /** The text of the first option: no CV. */
  empty: string;
  offer: { id?: string; cvLanguage?: string | null };
  value: CvChoice | null;
  onChange: (choice: CvChoice | null) => void;
  /** Tells how the list is used (see useKeyboardChoice). */
  listeners?: Pick<SelectHTMLAttributes<HTMLSelectElement>, 'onKeyDown' | 'onPointerDown'>;
}) {
  const { t } = useTranslation();
  const cvs = useCvChoices();
  const id = useId();
  const choices = orderCvChoices(cvs.data ?? [], offer);

  return (
    <div>
      <label htmlFor={id} className="text-sm font-medium">
        {label}
      </label>
      <select
        id={id}
        className={inputClass}
        value={value?.cvId ?? ''}
        disabled={cvs.isPending}
        {...listeners}
        onChange={(event) => {
          const cv = choices.find((c) => c.id === event.target.value);
          onChange(cv ? { cvId: cv.id, versionNo: cv.currentVersionNo } : null);
        }}
      >
        <option value="">{empty}</option>
        {choices.map((cv) => (
          <option key={cv.id} value={cv.id}>
            {t(
              offer.id && cv.sourceOfferId === offer.id
                ? 'offerCv.optionForOffer'
                : 'offerCv.option',
              { name: cv.name, n: cv.currentVersionNo, language: cv.language.toUpperCase() },
            )}
          </option>
        ))}
      </select>
      {cvs.isError && <p className="mt-1 text-sm text-red-700">{t('offerCv.listError')}</p>}
      {cvs.data?.length === 0 && <p className="mt-1 text-sm text-slate-600">{t('offerCv.none')}</p>}
    </div>
  );
}
