import { Link } from '@tanstack/react-router';
import { useDeferredValue, useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import {
  SOURCES,
  useChangeStage,
  useOffers,
  useStages,
  WORK_MODES,
  type OfferFilters,
  type OfferSource,
  type StageId,
  type WorkMode,
} from './api';
import { OffersHeader } from './components';
import { buttonClass, useDateFormat, useOfferShortcuts, useSalary, useStageLabel } from './hooks';
import { tableWrapClass } from '../../shared/ui/styles';

const selectClass =
  'mt-1 block rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm focus-visible:outline-2 focus-visible:outline-blue-600';

/** Offers as a table: search, filters, sorting and a stage change in every row. */
export function OffersPage() {
  const { t } = useTranslation();
  const stages = useStages();
  const stageLabel = useStageLabel(stages.data);
  const salary = useSalary();
  const dates = useDateFormat();
  const changeStage = useChangeStage();
  const [search, setSearch] = useState('');
  const [filters, setFilters] = useState<OfferFilters>({ sort: 'updated' });
  const q = useDeferredValue(search);
  const offers = useOffers({ ...filters, q });
  const [showFilters, setShowFilters] = useState(false);
  const [message, setMessage] = useState('');
  const searchInput = useRef<HTMLInputElement>(null);
  const ids = {
    search: useId(),
    stage: useId(),
    source: useId(),
    mode: useId(),
    sort: useId(),
    filters: useId(),
  };
  useOfferShortcuts();

  // Ctrl+F searches the offers (as in Offers_administrator).
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'f') {
        event.preventDefault();
        searchInput.current?.focus();
      }
    };

    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, []);

  const items = offers.data?.pages.flatMap((page) => page.items) ?? [];
  // The order is not a filter: it hides nothing.
  const active = [filters.stage, filters.source, filters.workMode].filter(Boolean).length;
  const filtered = q.trim() !== '' || active > 0;
  const set = (patch: { [K in keyof OfferFilters]?: OfferFilters[K] | undefined }) => {
    setFilters((current) =>
      Object.fromEntries(
        Object.entries({ ...current, ...patch }).filter(([, value]) => Boolean(value)),
      ),
    );
  };

  return (
    <>
      <OffersHeader view="table" />
      <p className="mb-4 text-sm text-slate-600">{t('offers.pasteHint')}</p>

      <div className="mb-4 flex flex-wrap items-end gap-4 rounded-xl border border-slate-200 bg-white p-4">
        <div className="min-w-56 flex-1">
          <label htmlFor={ids.search} className="text-sm font-medium">
            {t('offers.search')}
          </label>
          <input
            id={ids.search}
            ref={searchInput}
            type="search"
            className="mt-1 w-full rounded-md border border-slate-300 px-3 py-1.5 focus-visible:outline-2 focus-visible:outline-blue-600"
            value={search}
            onChange={(event) => {
              setSearch(event.target.value);
            }}
          />
        </div>
        <button
          type="button"
          className={buttonClass}
          aria-expanded={showFilters}
          aria-controls={ids.filters}
          onClick={() => {
            setShowFilters(!showFilters);
          }}
        >
          {active > 0 ? t('offers.filtersActive', { n: active }) : t('offers.filters')}{' '}
          <span aria-hidden="true">{showFilters ? '▴' : '▾'}</span>
        </button>
        {active > 0 && (
          <button
            type="button"
            className={buttonClass}
            onClick={() => {
              set({ stage: undefined, source: undefined, workMode: undefined });
              // This button goes away: the focus stays next to it.
              searchInput.current?.focus();
            }}
          >
            {t('offers.clearFilters')}
          </button>
        )}
        <div id={ids.filters} hidden={!showFilters} className="w-full">
          <div className="flex flex-wrap items-end gap-4">
            <div>
              <label htmlFor={ids.stage} className="text-sm font-medium">
                {t('offers.filter.stage')}
              </label>
              <select
                id={ids.stage}
                className={selectClass}
                value={filters.stage ?? ''}
                onChange={(event) => {
                  set({ stage: (event.target.value || undefined) as OfferFilters['stage'] });
                }}
              >
                <option value="">{t('offers.filter.all')}</option>
                <option value="inProgress">{t('offers.filter.inProgress')}</option>
                {stages.data?.map((stage) => (
                  <option key={stage.id} value={stage.id}>
                    {stageLabel(stage.id)}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor={ids.source} className="text-sm font-medium">
                {t('offers.filter.source')}
              </label>
              <select
                id={ids.source}
                className={selectClass}
                value={filters.source ?? ''}
                onChange={(event) => {
                  set({ source: (event.target.value || undefined) as OfferSource | undefined });
                }}
              >
                <option value="">{t('offers.filter.all')}</option>
                {SOURCES.map((source) => (
                  <option key={source} value={source}>
                    {t(`source.${source}`)}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor={ids.mode} className="text-sm font-medium">
                {t('offers.filter.workMode')}
              </label>
              <select
                id={ids.mode}
                className={selectClass}
                value={filters.workMode ?? ''}
                onChange={(event) => {
                  set({ workMode: (event.target.value || undefined) as WorkMode | undefined });
                }}
              >
                <option value="">{t('offers.filter.all')}</option>
                {WORK_MODES.map((mode) => (
                  <option key={mode} value={mode}>
                    {t(`workMode.${mode}`)}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor={ids.sort} className="text-sm font-medium">
                {t('offers.sort')}
              </label>
              <select
                id={ids.sort}
                className={selectClass}
                value={filters.sort ?? 'updated'}
                onChange={(event) => {
                  set({ sort: event.target.value as OfferFilters['sort'] });
                }}
              >
                {(['updated', 'applied', 'company', 'title', 'stage'] as const).map((sort) => (
                  <option key={sort} value={sort}>
                    {t(`offers.sort.${sort}`)}
                  </option>
                ))}
              </select>
            </div>
          </div>
        </div>
      </div>

      <p role="status" className={message ? 'mb-4 rounded-md bg-slate-100 p-3' : 'sr-only'}>
        {message}
      </p>

      {offers.isPending && <p aria-busy="true">{t('cvs.loading')}</p>}
      {offers.isError && (
        <div role="alert" className="rounded-md bg-red-50 p-4 text-red-800">
          <p>{t(errorKey(offers.error), { defaultValue: t('error.unknown') })}</p>
          <button
            type="button"
            className={`${buttonClass} mt-3`}
            onClick={() => void offers.refetch()}
          >
            {t('cvs.retry')}
          </button>
        </div>
      )}

      {offers.isSuccess && items.length === 0 && (
        <p className="text-slate-600">{t(filtered ? 'offers.noResults' : 'offers.empty')}</p>
      )}

      {items.length > 0 && (
        <div className={tableWrapClass}>
          <table className="w-full text-left text-sm">
            <thead className="bg-slate-50 text-slate-600">
              <tr>
                <th scope="col" className="px-4 py-3 font-medium">
                  {t('offers.col.position')}
                </th>
                <th scope="col" className="px-4 py-3 font-medium">
                  {t('offers.col.company')}
                </th>
                <th scope="col" className="px-4 py-3 font-medium">
                  {t('offers.col.stage')}
                </th>
                <th scope="col" className="hidden md:table-cell px-4 py-3 font-medium">
                  {t('offers.col.applied')}
                </th>
                <th scope="col" className="hidden lg:table-cell px-4 py-3 font-medium">
                  {t('offers.col.salary')}
                </th>
                <th scope="col" className="hidden lg:table-cell px-4 py-3 font-medium">
                  {t('offers.col.portal')}
                </th>
              </tr>
            </thead>
            <tbody>
              {items.map((offer) => {
                const stage = stages.data?.find((s) => s.id === offer.stage);
                return (
                  <tr key={offer.id} className="border-t border-slate-200">
                    <th scope="row" className="px-4 py-3 font-medium">
                      <Link
                        to="/offers/$offerId"
                        params={{ offerId: offer.id }}
                        className="text-blue-700 underline"
                      >
                        {offer.title}
                      </Link>
                    </th>
                    <td className="px-4 py-3">{offer.company}</td>
                    <td className="px-4 py-3">
                      <span className="inline-flex items-center gap-2">
                        <span
                          aria-hidden="true"
                          className="inline-block size-2.5 shrink-0 rounded-full"
                          style={{ backgroundColor: stage?.color ?? '#64748b' }}
                        />
                        <select
                          aria-label={t('offers.changeStage', { title: offer.title })}
                          className="rounded-md border border-slate-300 bg-white px-2 py-1"
                          value={offer.stage}
                          onChange={(event) => {
                            const next = event.target.value as StageId;
                            // mutateAsync: every change reports its own result, also when
                            // several overlap (mutate callbacks fire for the latest call only).
                            changeStage.mutateAsync({ id: offer.id, stage: next }).then(
                              () => {
                                setMessage(
                                  t('offers.stageChanged', {
                                    title: offer.title,
                                    stage: stageLabel(next),
                                  }),
                                );
                              },
                              (error: unknown) => {
                                setMessage(
                                  t(errorKey(error), { defaultValue: t('error.unknown') }),
                                );
                              },
                            );
                          }}
                        >
                          {stages.data?.map((s) => (
                            <option key={s.id} value={s.id}>
                              {stageLabel(s.id)}
                            </option>
                          ))}
                        </select>
                      </span>
                    </td>
                    <td className="hidden md:table-cell px-4 py-3">
                      {offer.appliedAt ? dates.format(new Date(offer.appliedAt)) : '—'}
                    </td>
                    <td className="hidden lg:table-cell px-4 py-3">{salary(offer) || '—'}</td>
                    <td className="hidden lg:table-cell px-4 py-3">
                      {t(`source.${offer.source}`)}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {offers.hasNextPage && (
        <button
          type="button"
          className={`${buttonClass} mt-4`}
          disabled={offers.isFetchingNextPage}
          onClick={() => void offers.fetchNextPage()}
        >
          {t('offers.loadMore')}
        </button>
      )}
    </>
  );
}
