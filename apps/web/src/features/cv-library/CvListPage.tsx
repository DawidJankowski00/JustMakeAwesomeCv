import type { Language } from '@jmac/cv-engine';
import { Link, useNavigate } from '@tanstack/react-router';
import { useCallback, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { tableWrapClass } from '../../shared/ui/styles';
import { useCreateCv, useCvs, useDeleteCv, useSetMaster, type CvSummary } from './api';
import { GuestMigration } from './GuestMigration';
import { VersionsDialog } from './VersionsDialog';

const MASTER_LANGUAGES = ['pl', 'en'] as const;

const button =
  'rounded-md border border-slate-300 bg-white px-3 py-1.5 text-sm hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-blue-600 disabled:opacity-60';

/** CVs of the account: main PL/EN CVs, all CVs, version history and moving guest CVs in. */
export function CvListPage() {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const cvs = useCvs();
  const create = useCreateCv();
  const remove = useDeleteCv();
  const setMaster = useSetMaster();
  const [message, setMessage] = useState('');
  const [versionsOf, setVersionsOf] = useState<CvSummary | null>(null);
  const closeVersions = useCallback(() => {
    setVersionsOf(null);
  }, []);
  const dateFormat = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });
  const language = (code: string) => t(`cvs.lang.${code}`, { defaultValue: code.toUpperCase() });
  const templateName = (id: string) => t(`tpl.${id}.label`, { defaultValue: id });
  const fail = (error: unknown) => {
    setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
  };

  const createNew = () => {
    const lang: Language = i18n.resolvedLanguage === 'pl' ? 'pl' : 'en';
    create.mutate(
      { name: t('cvs.newName'), lang },
      {
        onSuccess: (cv) => void navigate({ to: '/editor/$cvId', params: { cvId: cv.id } }),
        onError: fail,
      },
    );
  };

  return (
    <>
      <div className="mb-6 flex flex-wrap items-center justify-between gap-4">
        <h1 className="text-3xl font-bold">{t('cvs.title')}</h1>
        <button
          type="button"
          disabled={create.isPending}
          className="rounded-md bg-blue-700 px-4 py-2 font-semibold text-white hover:bg-blue-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-700 disabled:opacity-60"
          onClick={createNew}
        >
          {t('cvs.new')}
        </button>
      </div>

      <p role="status" className={message ? 'mb-6 rounded-md bg-slate-100 p-3' : 'sr-only'}>
        {message}
      </p>

      <GuestMigration onMessage={setMessage} />

      {cvs.isPending && <p aria-busy="true">{t('cvs.loading')}</p>}

      {cvs.isError && (
        <div role="alert" className="rounded-md bg-red-50 p-4 text-red-800">
          <p>{t(errorKey(cvs.error), { defaultValue: t('error.unknown') })}</p>
          <button type="button" className={`${button} mt-3`} onClick={() => void cvs.refetch()}>
            {t('cvs.retry')}
          </button>
        </div>
      )}

      {cvs.data && (
        <>
          <section aria-labelledby="masters-title" className="mb-10">
            <h2 id="masters-title" className="text-xl font-semibold">
              {t('cvs.masters')}
            </h2>
            <p className="mt-1 text-slate-600">{t('cvs.mastersHint')}</p>
            <div className="mt-4 grid gap-4 sm:grid-cols-2">
              {MASTER_LANGUAGES.map((code) => {
                const master = cvs.data.find((cv) => cv.isMaster && cv.language === code);
                return (
                  <div key={code} className="rounded-xl border border-slate-200 bg-white p-4">
                    <h3 className="text-sm font-medium text-slate-600">{language(code)}</h3>
                    {master ? (
                      <Link
                        to="/editor/$cvId"
                        params={{ cvId: master.id }}
                        className="mt-1 block font-semibold text-blue-700 underline"
                      >
                        {master.name}
                      </Link>
                    ) : (
                      <p className="mt-1 text-slate-500">{t('cvs.masterNone')}</p>
                    )}
                  </div>
                );
              })}
            </div>
          </section>

          <section aria-labelledby="all-title">
            <h2 id="all-title" className="text-xl font-semibold">
              {t('cvs.all')}
            </h2>
            {cvs.data.length === 0 ? (
              <p className="mt-4 text-slate-600">{t('cvs.empty')}</p>
            ) : (
              <div className={`mt-4 ${tableWrapClass}`}>
                <table className="w-full text-left text-sm">
                  <thead className="bg-slate-50 text-slate-600">
                    <tr>
                      <th scope="col" className="px-4 py-3 font-medium">
                        {t('cvs.col.name')}
                      </th>
                      <th scope="col" className="px-4 py-3 font-medium">
                        {t('cvs.col.language')}
                      </th>
                      <th scope="col" className="px-4 py-3 font-medium">
                        {t('cvs.col.template')}
                      </th>
                      <th scope="col" className="px-4 py-3 font-medium">
                        {t('cvs.col.version')}
                      </th>
                      <th scope="col" className="px-4 py-3 font-medium">
                        {t('cvs.col.updated')}
                      </th>
                      <th scope="col" className="px-4 py-3 font-medium">
                        <span className="sr-only">{t('cvs.col.actions')}</span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {cvs.data.map((cv) => (
                      <tr key={cv.id} className="border-t border-slate-200">
                        <th scope="row" className="px-4 py-3 font-medium">
                          <Link
                            to="/editor/$cvId"
                            params={{ cvId: cv.id }}
                            className="text-blue-700 underline"
                          >
                            {cv.name}
                          </Link>
                          {cv.isMaster && (
                            <span className="ml-2 rounded bg-emerald-100 px-2 py-0.5 text-xs text-emerald-800">
                              {t('cvs.isMaster')}
                            </span>
                          )}
                        </th>
                        <td className="px-4 py-3">{language(cv.language)}</td>
                        <td className="px-4 py-3">{templateName(cv.templateId)}</td>
                        <td className="px-4 py-3">{cv.currentVersionNo}</td>
                        <td className="px-4 py-3">{dateFormat.format(new Date(cv.updatedAt))}</td>
                        <td className="px-4 py-3">
                          <div className="flex flex-wrap justify-end gap-2">
                            <button
                              type="button"
                              className={button}
                              aria-label={`${t('cvs.versions')}: ${cv.name}`}
                              onClick={() => {
                                setVersionsOf(cv);
                              }}
                            >
                              {t('cvs.versions')}
                            </button>
                            {!cv.isMaster && (
                              <button
                                type="button"
                                className={button}
                                disabled={setMaster.isPending}
                                aria-label={`${t('cvs.makeMaster')}: ${cv.name}`}
                                onClick={() => {
                                  setMaster.mutate(
                                    { id: cv.id, language: cv.language },
                                    {
                                      onSuccess: () => {
                                        setMessage(
                                          t('cvs.masterSet', {
                                            name: cv.name,
                                            lang: language(cv.language),
                                          }),
                                        );
                                      },
                                      onError: fail,
                                    },
                                  );
                                }}
                              >
                                {t('cvs.makeMaster')}
                              </button>
                            )}
                            <button
                              type="button"
                              className={`${button} text-red-700`}
                              disabled={remove.isPending}
                              aria-label={`${t('cvs.delete')}: ${cv.name}`}
                              onClick={() => {
                                if (window.confirm(t('cvs.confirmDelete', { name: cv.name }))) {
                                  remove.mutate(cv.id, {
                                    onSuccess: () => {
                                      setMessage(t('cvs.deleted'));
                                    },
                                    onError: fail,
                                  });
                                }
                              }}
                            >
                              {t('cvs.delete')}
                            </button>
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      )}

      {versionsOf && (
        <VersionsDialog cv={versionsOf} onClose={closeVersions} onMessage={setMessage} />
      )}
    </>
  );
}
