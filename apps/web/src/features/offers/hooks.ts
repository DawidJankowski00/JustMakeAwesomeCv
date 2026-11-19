import { useNavigate } from '@tanstack/react-router';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import type { OfferSummary, Stage, StageId } from './api';

export const buttonClass =
  'rounded-md border border-slate-300 bg-white px-3 py-1.5 text-sm hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-blue-600 disabled:opacity-60';
export const primaryClass =
  'rounded-md bg-blue-700 px-4 py-2 font-semibold text-white hover:bg-blue-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-700 disabled:opacity-60';
export const inputClass =
  'mt-1 w-full rounded-md border border-slate-300 bg-white px-3 py-2 focus-visible:outline-2 focus-visible:outline-blue-600';

/** Stage name in the interface language (the API sends Polish and English labels). */
export function useStageLabel(stages: Stage[] | undefined) {
  const { i18n } = useTranslation();
  return (id: StageId) => {
    const stage = stages?.find((s) => s.id === id);
    if (!stage) {
      return id;
    }

    return i18n.resolvedLanguage === 'pl' ? stage.labelPl : stage.labelEn;
  };
}

/** "12 000–18 000 PLN per month", or an empty string without a salary. */
export function useSalary() {
  const { t, i18n } = useTranslation();
  const number = new Intl.NumberFormat(i18n.resolvedLanguage, { maximumFractionDigits: 0 });
  return (
    offer: Pick<OfferSummary, 'salaryMin' | 'salaryMax' | 'salaryCurrency' | 'salaryPeriod'>,
  ) => {
    const { salaryMin: min, salaryMax: max } = offer;
    if (min === null && max === null) {
      return '';
    }

    const range =
      min !== null && max !== null && min !== max
        ? `${number.format(min)}–${number.format(max)}`
        : number.format(min ?? max ?? 0);
    const period = offer.salaryPeriod ? ` ${t(`period.${offer.salaryPeriod}`)}` : '';
    return `${range} ${offer.salaryCurrency ?? ''}${period}`.replace(/\s+/g, ' ').trim();
  };
}

export function useDateFormat() {
  const { i18n } = useTranslation();
  return new Intl.DateTimeFormat(i18n.resolvedLanguage, { dateStyle: 'medium' });
}

const isEditable = (target: EventTarget | null) =>
  target instanceof HTMLElement &&
  (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName));

/**
 * Shortcuts of the offer pages (as in Offers_administrator): Ctrl+N adds an offer, and pasting a link
 * outside a form field starts a new offer from it.
 */
export function useOfferShortcuts() {
  const navigate = useNavigate();

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'n') {
        event.preventDefault();
        void navigate({ to: '/offers/new' });
      }
    };
    const onPaste = (event: ClipboardEvent) => {
      if (isEditable(event.target)) {
        return;
      }

      const text = event.clipboardData?.getData('text/plain').trim() ?? '';
      if (/^https?:\/\/\S+$/i.test(text)) {
        event.preventDefault();
        void navigate({ to: '/offers/new', search: { url: text } });
      }
    };

    window.addEventListener('keydown', onKey);
    window.addEventListener('paste', onPaste);
    return () => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('paste', onPaste);
    };
  }, [navigate]);
}
