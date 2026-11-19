import { createTranslator, hasContent, listTemplates } from '@jmac/cv-engine';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';

interface SavedModalProps {
  defaultName: string;
  onClose: () => void;
}

/** CVs saved in this browser: save the current one, load, overwrite or delete. */
export function SavedModal({ defaultName, onClose }: SavedModalProps) {
  const { t } = useTranslation();
  const saved = useEditorStore((s) => s.saved);
  const lang = useEditorStore((s) => s.cv.settings.lang);
  const { saveCurrent, overwriteSaved, deleteSaved, loadSaved, showToast } =
    useEditorStore.getState();
  const [name, setName] = useState(defaultName);
  const input = useRef<HTMLInputElement>(null);
  const titleId = useId();
  const templateNames = useMemo(
    () =>
      new Map(
        listTemplates(createTranslator('en').t).map(({ id, template }) => [id, template.label]),
      ),
    [],
  );

  useEffect(() => {
    input.current?.focus();
    input.current?.select();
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

  const save = () => {
    const entry = saveCurrent(name.trim() || defaultName);
    setName('');
    showToast(t('saved.toastSaved', { name: entry.name }));
  };

  const locale = lang === 'pl' ? 'pl-PL' : 'en-GB';

  return (
    <div
      className="modal-backdrop"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <div className="modal" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <div className="modal-head">
          <h3 id={titleId}>{t('saved.title')}</h3>
          <button
            type="button"
            className="icon-btn"
            title={t('saved.close')}
            aria-label={t('saved.close')}
            onClick={onClose}
          >
            ✕
          </button>
        </div>
        <div className="modal-save-row">
          <input
            ref={input}
            type="text"
            value={name}
            placeholder={t('saved.namePh')}
            aria-label={t('saved.namePh')}
            onChange={(event) => {
              setName(event.target.value);
            }}
            onKeyDown={(event) => {
              if (event.key === 'Enter') {
                event.preventDefault();
                save();
              }
            }}
          />
          <button type="button" className="btn primary" onClick={save}>
            {t('saved.saveBtn')}
          </button>
        </div>
        <div className="saved-list">
          {saved.length === 0 && <p className="empty">{t('saved.empty')}</p>}
          {saved.map((item) => {
            const templateId = item.data.settings.template;
            const templateName = t(`tpl.${templateId}.label`, {
              defaultValue: templateNames.get(templateId) ?? templateId,
            });
            const date = new Date(item.updatedAt).toLocaleString(locale, {
              dateStyle: 'medium',
              timeStyle: 'short',
            });
            return (
              <div className="saved-item" key={item.id}>
                <div className="saved-info">
                  <div className="saved-name">{item.name}</div>
                  <div className="saved-meta">
                    {templateName} · {date}
                  </div>
                </div>
                <div className="saved-actions">
                  <button
                    type="button"
                    className="btn small primary"
                    onClick={() => {
                      if (
                        hasContent(useEditorStore.getState().cv) &&
                        !window.confirm(t('saved.confirmLoad', { name: item.name }))
                      ) {
                        return;
                      }

                      loadSaved(item.id);
                      onClose();
                      showToast(t('saved.toastLoaded', { name: item.name }));
                    }}
                  >
                    {t('saved.load')}
                  </button>
                  <button
                    type="button"
                    className="btn small"
                    title={t('saved.overwrite')}
                    aria-label={`${t('saved.overwrite')}: ${item.name}`}
                    onClick={() => {
                      overwriteSaved(item.id);
                      showToast(t('saved.toastUpdated', { name: item.name }));
                    }}
                  >
                    ↻
                  </button>
                  <button
                    type="button"
                    className="icon-btn del"
                    title={t('saved.delete')}
                    aria-label={`${t('saved.delete')}: ${item.name}`}
                    onClick={() => {
                      if (!window.confirm(t('saved.confirmDelete', { name: item.name }))) {
                        return;
                      }

                      deleteSaved(item.id);
                      showToast(t('saved.toastDeleted', { name: item.name }));
                    }}
                  >
                    ✕
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </div>
    </div>
  );
}
