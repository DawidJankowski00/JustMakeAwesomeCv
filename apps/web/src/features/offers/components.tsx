import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import type { Stage } from './api';
import { primaryClass } from './hooks';

export function StageBadge({ stage, label }: { stage: Stage | undefined; label: string }) {
  return (
    <span className="inline-flex items-center gap-1.5 rounded-full border border-slate-200 bg-white px-2 py-0.5 text-xs font-medium text-slate-800">
      <span
        aria-hidden="true"
        className="inline-block size-2.5 rounded-full"
        style={{ backgroundColor: stage?.color ?? '#64748b' }}
      />
      {label}
    </span>
  );
}

/** Title, table/board switch and "New offer" of the offer pages. */
export function OffersHeader({ view }: { view: 'table' | 'board' }) {
  const { t } = useTranslation();
  const tab = (active: boolean) =>
    `rounded-md px-3 py-1.5 text-sm font-medium ${active ? 'bg-slate-900 text-white' : 'text-slate-700 hover:bg-slate-100'}`;

  return (
    <div className="mb-6 flex flex-wrap items-center justify-between gap-4">
      <h1 className="text-3xl font-bold">{t('offers.title')}</h1>
      <div className="flex flex-wrap items-center gap-3">
        <nav
          aria-label={t('offers.views')}
          className="flex gap-1 rounded-lg border border-slate-200 bg-white p-1"
        >
          <Link
            to="/offers"
            className={tab(view === 'table')}
            aria-current={view === 'table' ? 'page' : undefined}
          >
            {t('offers.view.table')}
          </Link>
          <Link
            to="/offers/board"
            className={tab(view === 'board')}
            aria-current={view === 'board' ? 'page' : undefined}
          >
            {t('offers.view.board')}
          </Link>
        </nav>
        <Link to="/offers/new" className={primaryClass}>
          {t('offers.new')}
        </Link>
      </div>
    </div>
  );
}
