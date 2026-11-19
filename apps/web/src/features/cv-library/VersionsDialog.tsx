import { parseCvData, type Language } from '@jmac/cv-engine';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CvFrame } from '../../cv-frame/CvFrame';
import { errorKey } from '../../shared/api';
import { useCvVersion, useCvVersions, useRestoreVersion, type CvSummary } from './api';

interface VersionsDialogProps {
  cv: CvSummary;
  onClose: () => void;
  onMessage: (message: string) => void;
}

/** Version history of a CV: preview any version and restore it as a new version. */
export function VersionsDialog({ cv, onClose, onMessage }: VersionsDialogProps) {
  const { t, i18n } = useTranslation();
  const versions = useCvVersions(cv.id);
  const [selected, setSelected] = useState<number | null>(null);
  const version = useCvVersion(cv.id, selected);
  const restore = useRestoreVersion(cv.id);
  const titleId = useId();
  const closeButton = useRef<HTMLButtonElement>(null);
  const dateFormat = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

  useEffect(() => {
    closeButton.current?.focus();
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onClose();
      }
    };

    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('keydown', onKey);
    };
  }, [onClose]);

  const preview = useMemo(() => {
    if (!version.data) {
      return null;
    }

    const parsed = parseCvData(version.data.content, version.data.language as Language);
    return parsed.ok ? parsed.state : null;
  }, [version.data]);

  const current = versions.data?.[0]?.versionNo;

  return (
    <div
      className="fixed inset-0 z-50 flex items-start justify-center overflow-y-auto bg-slate-900/50 p-4"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        className="w-full max-w-5xl rounded-xl bg-white p-6 shadow-xl"
      >
        <div className="flex items-center justify-between gap-4">
          <h2 id={titleId} className="text-xl font-semibold">
            {t('versions.title', { name: cv.name })}
          </h2>
          <button
            ref={closeButton}
            type="button"
            className="rounded-md border border-slate-300 px-3 py-1.5 hover:bg-slate-100"
            onClick={onClose}
          >
            {t('versions.close')}
          </button>
        </div>

        <div className="mt-4 grid gap-6 md:grid-cols-[18rem_1fr]">
          <ol className="space-y-1" aria-busy={versions.isPending}>
            {versions.data?.map((item) => (
              <li key={item.id}>
                <button
                  type="button"
                  aria-pressed={selected === item.versionNo}
                  className={`w-full rounded-md border px-3 py-2 text-left hover:bg-slate-50 ${
                    selected === item.versionNo ? 'border-blue-600 bg-blue-50' : 'border-slate-200'
                  }`}
                  onClick={() => {
                    setSelected(item.versionNo);
                  }}
                >
                  <span className="font-medium">
                    {t('versions.number', { n: item.versionNo })}
                    {item.versionNo === current && ` (${t('versions.current')})`}
                  </span>
                  <span className="block text-sm text-slate-600">
                    {t(`versions.author.${item.createdBy}`)} ·{' '}
                    {dateFormat.format(new Date(item.createdAt))}
                  </span>
                  {item.changeNote && (
                    <span className="block text-sm text-slate-600">{item.changeNote}</span>
                  )}
                </button>
              </li>
            ))}
          </ol>

          <div>
            {selected === null && <p className="text-slate-600">{t('versions.select')}</p>}
            {selected !== null && (
              <>
                <div className="flex items-center justify-between gap-4">
                  <h3 className="font-medium">{t('versions.preview', { n: selected })}</h3>
                  {selected !== current && (
                    <button
                      type="button"
                      disabled={restore.isPending}
                      className="rounded-md bg-blue-700 px-3 py-1.5 font-semibold text-white hover:bg-blue-800 disabled:opacity-60"
                      onClick={() => {
                        restore.mutate(selected, {
                          onSuccess: (restored) => {
                            onMessage(
                              t('versions.restored', { n: selected, m: restored.versionNo }),
                            );
                            void versions.refetch();
                            setSelected(restored.versionNo);
                          },
                          onError: (error) => {
                            onMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
                          },
                        });
                      }}
                    >
                      {t('versions.restore')}
                    </button>
                  )}
                </div>
                <div className="mt-3 rounded-md bg-slate-100 p-3" aria-busy={version.isPending}>
                  {preview && (
                    <CvFrame
                      cv={preview}
                      target={Number(preview.settings.fit) || 0}
                      width={560}
                      title={t('versions.preview', { n: selected })}
                    />
                  )}
                </div>
              </>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
