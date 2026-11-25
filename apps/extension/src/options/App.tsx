import { useId, useState } from 'react';
import { config } from '../shared/config';
import type { Language } from '../shared/i18n';
import { send } from '../shared/send';
import { isValidPort, saveSettings, type Settings } from '../shared/settings';
import { useDocumentLanguage, useTranslation } from '../ui/hooks';

/** Language and the defaults of the save form; saved as soon as they change. */
export function App() {
  const { t, language, settings, loaded } = useTranslation();
  useDocumentLanguage(language);
  const [saved, setSaved] = useState(false);
  const [portDraft, setPortDraft] = useState<string | null>(null);
  const [portError, setPortError] = useState<string | null>(null);
  const [disconnectedNotice, setDisconnectedNotice] = useState(false);
  const id = useId();
  const local = config.auth === 'local';
  const portInput = portDraft ?? String(settings.localPort);

  const update = (patch: Partial<Settings>) => {
    setSaved(false);
    setDisconnectedNotice(false);
    void saveSettings(patch).then(() => {
      setSaved(true);
    });
  };

  const handlePortChange = (raw: string) => {
    setPortDraft(raw);
    const parsed = Number(raw.trim());
    if (!isValidPort(parsed)) {
      setPortError(t('local.invalidPort'));
      return;
    }

    setPortError(null);
    update({ localPort: parsed });
  };

  const disconnect = () => {
    setSaved(false);
    void send({ type: 'signOut' }).then(() => {
      setDisconnectedNotice(true);
    });
  };

  if (!loaded) {
    return null;
  }

  return (
    <main className="mx-auto max-w-xl space-y-4 p-6">
      <h1 className="text-xl font-semibold">{t('options.title')}</h1>
      {local && (
        <section className="space-y-3 rounded-md border border-slate-200 p-4">
          <div>
            <label htmlFor={`${id}-port`} className="field-label">
              {t('local.port')}
            </label>
            <input
              id={`${id}-port`}
              type="number"
              min={1}
              max={65535}
              className="field-input"
              value={portInput}
              onChange={(event) => {
                handlePortChange(event.target.value);
              }}
            />
            {portError && (
              <p role="alert" className="mt-1 text-xs text-red-700">
                {portError}
              </p>
            )}
          </div>
          <div>
            <button type="button" className="button-secondary" onClick={disconnect}>
              {t('local.disconnect')}
            </button>
          </div>
        </section>
      )}
      <div>
        <label htmlFor={`${id}-language`} className="field-label">
          {t('options.language')}
        </label>
        <select
          id={`${id}-language`}
          className="field-input"
          value={settings.language}
          onChange={(event) => {
            update({ language: event.target.value as Language });
          }}
        >
          <option value="en">English</option>
          <option value="pl">Polski</option>
        </select>
      </div>
      <div>
        <label htmlFor={`${id}-stage`} className="field-label">
          {t('options.defaultStage')}
        </label>
        <select
          id={`${id}-stage`}
          className="field-input"
          value={settings.defaultStage}
          onChange={(event) => {
            update({ defaultStage: event.target.value as Settings['defaultStage'] });
          }}
        >
          <option value="Saved">{t('stage.Saved')}</option>
          <option value="Applied">{t('stage.Applied')}</option>
        </select>
      </div>
      <div>
        <label htmlFor={`${id}-cv`} className="field-label">
          {t('options.cvLanguage')}
        </label>
        <select
          id={`${id}-cv`}
          className="field-input"
          value={settings.cvLanguage ?? ''}
          onChange={(event) => {
            const value = event.target.value;
            update({ cvLanguage: value === 'pl' || value === 'en' ? value : null });
          }}
        >
          <option value="">{t('cvLanguage.none')}</option>
          <option value="pl">{t('cvLanguage.pl')}</option>
          <option value="en">{t('cvLanguage.en')}</option>
        </select>
      </div>
      <p role="status" className="min-h-5 text-sm text-emerald-800">
        {disconnectedNotice ? t('local.disconnectedStatus') : saved ? t('options.saved') : ''}
      </p>
      <p className="text-xs text-slate-600">{t('options.privacy')}</p>
    </main>
  );
}
