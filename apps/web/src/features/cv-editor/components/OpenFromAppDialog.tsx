import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../../shared/api';
import { useAppCvs, type AppCv } from '../appCvs';
import { AppDialog } from './AppDialog';

/** The CVs saved in the app: search and open one. The CV of this browser stays in this browser. */
export function OpenFromAppDialog({
  onOpen,
  onClose,
}: {
  onOpen: (cv: AppCv) => void;
  onClose: () => void;
}) {
  const { t, i18n } = useTranslation();
  const cvs = useAppCvs();
  const [query, setQuery] = useState('');
  const found = useMemo(() => {
    const wanted = query.trim().toLocaleLowerCase();
    return (cvs.data ?? []).filter((cv) => cv.name.toLocaleLowerCase().includes(wanted));
  }, [cvs.data, query]);

  return (
    <AppDialog title={t('appCv.openTitle')} onClose={onClose}>
      <div className="modal-save-row">
        <input
          type="search"
          value={query}
          placeholder={t('appCv.search')}
          aria-label={t('appCv.search')}
          onChange={(event) => {
            setQuery(event.target.value);
          }}
        />
      </div>
      <p className="app-note">{t('appCv.openNote')}</p>
      <div className="saved-list" aria-busy={cvs.isPending}>
        {cvs.isPending && <p className="empty">{t('cvs.loading')}</p>}
        {cvs.isError && (
          <div role="alert" className="app-alert">
            <p>{t(errorKey(cvs.error), { defaultValue: t('error.unknown') })}</p>
            <button type="button" className="btn small" onClick={() => void cvs.refetch()}>
              {t('cvs.retry')}
            </button>
          </div>
        )}
        {cvs.isSuccess && found.length === 0 && (
          <p className="empty">{t(cvs.data.length === 0 ? 'cvs.empty' : 'appCv.noneFound')}</p>
        )}
        {found.map((cv) => (
          <div className="saved-item" key={cv.id}>
            <div className="saved-info">
              <div className="saved-name">{cv.name}</div>
              <div className="saved-meta">
                {[
                  cv.language.toUpperCase(),
                  ...(cv.isMaster ? [t('appCv.isMain')] : []),
                  new Date(cv.updatedAt).toLocaleString(i18n.resolvedLanguage, {
                    dateStyle: 'medium',
                    timeStyle: 'short',
                  }),
                ].join(' · ')}
              </div>
            </div>
            <div className="saved-actions">
              <button
                type="button"
                className="btn small primary"
                aria-label={`${t('appCv.open')}: ${cv.name}`}
                onClick={() => {
                  onOpen(cv);
                }}
              >
                {t('appCv.open')}
              </button>
            </div>
          </div>
        ))}
      </div>
    </AppDialog>
  );
}
