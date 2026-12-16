import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { buttonClass } from './styles';

/** The optional fields of a form, folded under a button that says how many are filled in. */
export function MoreDetails({
  open,
  filled,
  onToggle,
  children,
}: {
  open: boolean;
  filled: number;
  onToggle: () => void;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const contentId = useId();

  return (
    <div className="sm:col-span-2">
      <button
        type="button"
        className={buttonClass}
        aria-expanded={open}
        aria-controls={contentId}
        onClick={onToggle}
      >
        {filled > 0 ? t('form.moreFilled', { n: filled }) : t('form.moreDetails')}{' '}
        <span aria-hidden="true">{open ? '▴' : '▾'}</span>
      </button>
      <div id={contentId} hidden={!open}>
        <div className="mt-4 grid gap-4 sm:grid-cols-2">{children}</div>
      </div>
    </div>
  );
}
