import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, errorKey, unwrap, type Schemas } from '../../shared/api';

type StageId = Schemas['StageId'];
type Stage = Schemas['StageResponse'];

/** One hue for magnitude (validated: contrast >= 3:1 on the white card). */
const BAR_COLOR = '#2563eb';

function useStageNames() {
  const { i18n } = useTranslation();
  const stages = useQuery({
    queryKey: ['stages'],
    staleTime: Infinity,
    queryFn: () => unwrap(api.GET('/api/v1/stages')),
  });
  return {
    stages: stages.data,
    name: (id: StageId) => {
      const stage = stages.data?.find((s) => s.id === id);
      return stage ? (i18n.resolvedLanguage === 'pl' ? stage.labelPl : stage.labelEn) : id;
    },
  };
}

function Tile({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-4">
      <p className="text-sm text-slate-600">{label}</p>
      <p className="mt-1 text-3xl font-bold tabular-nums">{value}</p>
    </div>
  );
}

interface BarRow {
  id: StageId;
  label: string;
  value: number;
  /** Extra text after the value (e.g. a share). */
  note?: string;
  stage?: Stage | undefined;
}

/**
 * Horizontal bars as a table: names and values stay readable text (a table view by construction),
 * bars only show the proportion. Thin bars from one baseline, rounded at the data end.
 */
function BarTable({ caption, rows }: { caption: string; rows: BarRow[] }) {
  const max = Math.max(1, ...rows.map((row) => row.value));
  return (
    <table className="w-full text-sm">
      <caption className="sr-only">{caption}</caption>
      <tbody>
        {rows.map((row) => (
          <tr
            key={row.id}
            title={`${row.label}: ${String(row.value)}${row.note ? ` (${row.note})` : ''}`}
          >
            <th scope="row" className="w-48 py-1.5 pr-3 text-left font-normal">
              <span className="inline-flex items-center gap-2">
                {row.stage && (
                  <span
                    aria-hidden="true"
                    className="inline-block size-2.5 shrink-0 rounded-full"
                    style={{ backgroundColor: row.stage.color }}
                  />
                )}
                {row.label}
              </span>
            </th>
            <td className="py-1.5" aria-hidden="true">
              <div className="h-4 w-full">
                <div
                  className="h-4 rounded-r"
                  style={{
                    width: `${String((row.value / max) * 100)}%`,
                    minWidth: row.value > 0 ? 4 : 0,
                    backgroundColor: BAR_COLOR,
                  }}
                />
              </div>
            </td>
            <td className="w-32 py-1.5 pl-3 text-right tabular-nums text-slate-800">
              {row.value}
              {row.note && <span className="block text-xs text-slate-500">{row.note}</span>}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Recruitment statistics: totals, the funnel, offers per stage and time spent in stages. */
export function StatsPage() {
  const { t, i18n } = useTranslation();
  const { stages, name } = useStageNames();
  const stats = useQuery({
    queryKey: ['stats'],
    queryFn: () => unwrap(api.GET('/api/v1/stats/funnel')),
  });
  const percent = new Intl.NumberFormat(i18n.resolvedLanguage, {
    style: 'percent',
    maximumFractionDigits: 0,
  });
  const days = new Intl.NumberFormat(i18n.resolvedLanguage, { maximumFractionDigits: 1 });

  return (
    <>
      <h1 className="mb-6 text-3xl font-bold">{t('stats.title')}</h1>
      {stats.isPending && <p aria-busy="true">{t('cvs.loading')}</p>}
      {stats.isError && (
        <p role="alert" className="rounded-md bg-red-50 p-4 text-red-800">
          {t(errorKey(stats.error), { defaultValue: t('error.unknown') })}
        </p>
      )}
      {stats.data && (
        <div className="grid gap-6">
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Tile label={t('stats.total')} value={String(stats.data.totalOffers)} />
            <Tile label={t('stats.applied')} value={String(stats.data.applied)} />
            <Tile label={t('stats.inProgress')} value={String(stats.data.inProgress)} />
            <Tile
              label={t('stats.responseRate')}
              value={
                stats.data.responseRate === null ? '—' : percent.format(stats.data.responseRate)
              }
            />
          </div>

          <section
            aria-labelledby="funnel-title"
            className="rounded-xl border border-slate-200 bg-white p-6"
          >
            <h2 id="funnel-title" className="text-xl font-semibold">
              {t('stats.funnel')}
            </h2>
            <p className="mb-4 mt-1 text-sm text-slate-600">{t('stats.funnelHint')}</p>
            {stats.data.applied === 0 ? (
              <p className="text-slate-500">{t('stats.none')}</p>
            ) : (
              <BarTable
                caption={t('stats.funnel')}
                rows={stats.data.funnel.map((step) => ({
                  id: step.stage,
                  label: name(step.stage),
                  value: step.reached,
                  note: t('stats.share', {
                    p: Math.round((step.reached / Math.max(1, stats.data.applied)) * 100),
                  }),
                  stage: stages?.find((s) => s.id === step.stage),
                }))}
              />
            )}
          </section>

          <div className="grid gap-6 lg:grid-cols-2">
            <section
              aria-labelledby="current-title"
              className="rounded-xl border border-slate-200 bg-white p-6"
            >
              <h2 id="current-title" className="mb-4 text-xl font-semibold">
                {t('stats.current')}
              </h2>
              {stats.data.totalOffers === 0 ? (
                <p className="text-slate-500">{t('stats.none')}</p>
              ) : (
                <BarTable
                  caption={t('stats.current')}
                  rows={stats.data.current.map((item) => ({
                    id: item.stage,
                    label: name(item.stage),
                    value: item.count,
                    stage: stages?.find((s) => s.id === item.stage),
                  }))}
                />
              )}
            </section>

            <section
              aria-labelledby="time-title"
              className="rounded-xl border border-slate-200 bg-white p-6"
            >
              <h2 id="time-title" className="mb-4 text-xl font-semibold">
                {t('stats.time')}
              </h2>
              {stats.data.timeInStage.length === 0 ? (
                <p className="text-slate-500">{t('stats.none')}</p>
              ) : (
                <table className="w-full text-sm">
                  <caption className="sr-only">{t('stats.time')}</caption>
                  <tbody>
                    {stats.data.timeInStage.map((item) => (
                      <tr key={item.stage} className="border-t border-slate-100 first:border-0">
                        <th scope="row" className="py-2 pr-3 text-left font-normal">
                          {name(item.stage)}
                        </th>
                        <td className="py-2 text-right tabular-nums">
                          {t('stats.days', { n: days.format(item.averageDays) })}
                          <span className="block text-xs text-slate-500">
                            {t('stats.samples', { n: item.samples })}
                          </span>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </section>
          </div>
        </div>
      )}
    </>
  );
}
