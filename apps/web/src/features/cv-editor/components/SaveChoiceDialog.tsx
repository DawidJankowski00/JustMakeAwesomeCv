import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';
import { AppDialog } from './AppDialog';

/** Save for someone who is not signed in: what this browser already does, and what saving to the app adds. */
export function SaveChoiceDialog({
  onSaveToApp,
  onKeepCopy,
  onClose,
}: {
  /** Signs in and goes on saving; missing when there is no app to save to. */
  onSaveToApp: (() => void) | undefined;
  onKeepCopy: () => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const storageError = useEditorStore((s) => s.storageError);

  return (
    <AppDialog title={t('editor.saveTitle')} onClose={onClose}>
      <p className="app-note">{t(storageError ? 'editor.saveFailed' : 'editor.saveKept')}</p>
      {onSaveToApp && <p className="app-note">{t('editor.saveApp')}</p>}
      <p className="app-note">{t('editor.saveCopy')}</p>
      <div className="app-actions">
        <button type="button" className="btn ghost" onClick={onKeepCopy}>
          {t('editor.keepCopy')}
        </button>
        {onSaveToApp && (
          <button type="button" className="btn primary" onClick={onSaveToApp}>
            {t('appCv.saveButton')}
          </button>
        )}
      </div>
    </AppDialog>
  );
}
