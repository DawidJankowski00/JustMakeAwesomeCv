import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from '../../../shared/api';
import {
  createRequestKeys,
  makeMain,
  readETag,
  saveToApp,
  useAppCvs,
  type SaveTarget,
} from '../appCvs';
import { useEditorStore } from '../store';
import { AppDialog } from './AppDialog';

export interface SavedToApp {
  id: string;
  name: string;
  versionNo: number;
  /** The editor still shows exactly what was saved. */
  unchanged: boolean;
  /** Saved, but it could not be made the main CV. */
  mainFailed: boolean;
}

/** Saves the CV of this browser in the app: as a new CV or as a new version of a saved one. */
export function SaveToAppDialog({
  defaultName,
  onSaved,
  onClose,
}: {
  defaultName: string;
  /** `withPdf`: the user asked for the PDF too. */
  onSaved: (result: SavedToApp, withPdf: boolean) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const language = useEditorStore((s) => s.cv.settings.lang);
  const cvs = useAppCvs();
  // A version in another language would change the language of the saved CV.
  const candidates = (cvs.data ?? []).filter((cv) => cv.language === language);
  const [asVersion, setAsVersion] = useState(false);
  const [cvId, setCvId] = useState('');
  const [name, setName] = useState(defaultName.slice(0, 200));
  const [main, setMain] = useState(false);
  const [etag, setETag] = useState<{ cvId: string; value: string | null } | null>(null);
  const [saving, setSaving] = useState(false);
  const [conflict, setConflict] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [requestKey] = useState(createRequestKeys);
  const groupName = useId();
  const chosen = asVersion ? candidates.find((cv) => cv.id === cvId) : undefined;
  const alreadyMain = chosen?.isMaster === true;
  const ready = asVersion ? etag?.cvId === chosen?.id && chosen !== undefined : name.trim() !== '';

  // What the new version is based on, read when the CV is chosen: a change made since is noticed.
  useEffect(() => {
    if (!asVersion || cvId === '') {
      return;
    }

    let current = true;
    readETag(cvId)
      .then((value) => {
        if (current) {
          setETag({ cvId, value });
        }
      })
      .catch((failure: unknown) => {
        if (current) {
          setError(failure);
        }
      });
    return () => {
      current = false;
    };
  }, [asVersion, cvId]);

  const save = async (overwrite: boolean, withPdf: boolean) => {
    const { cv } = useEditorStore.getState();
    const target: SaveTarget = {
      cvId: chosen?.id ?? null,
      name: name.trim(),
      main,
    };
    setSaving(true);
    setError(null);
    try {
      const base = chosen ? (overwrite ? await readETag(chosen.id) : (etag?.value ?? null)) : null;
      const result = await saveToApp(cv, target, base, requestKey(cv, target, base));
      let mainFailed = false;
      if (chosen && main && !alreadyMain) {
        mainFailed = await makeMain(result.id, language).then(
          () => false,
          () => true,
        );
      }

      await client.invalidateQueries({ queryKey: ['cvs'] });
      onSaved({ ...result, mainFailed, unchanged: useEditorStore.getState().cv === cv }, withPdf);
    } catch (failure) {
      setSaving(false);
      const changed = failure instanceof ApiError && failure.status === 412;
      setConflict(changed);
      setError(changed ? null : failure);
    }
  };

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    if (ready && !saving) {
      // Enter and the first button save; the other button also prints.
      const button = (event.nativeEvent as SubmitEvent).submitter;
      void save(false, button?.getAttribute('value') === 'pdf');
    }
  };

  return (
    <AppDialog title={t('appCv.saveTitle')} onClose={onClose}>
      <p className="app-note">{t('appCv.saveNote')}</p>
      <form className="app-form" onSubmit={submit}>
        <fieldset>
          <legend className="sr-only">{t('appCv.saveTitle')}</legend>
          <label>
            <input
              type="radio"
              name={groupName}
              checked={!asVersion}
              onChange={() => {
                setAsVersion(false);
                setConflict(false);
                setError(null);
              }}
            />
            {t('appCv.asNew')}
          </label>
          <label>
            <input
              type="radio"
              name={groupName}
              checked={asVersion}
              disabled={candidates.length === 0}
              onChange={() => {
                setAsVersion(true);
                setError(null);
              }}
            />
            {t('appCv.asVersion')}
          </label>
        </fieldset>
        {asVersion ? (
          <label className="app-field">
            <span>{t('appCv.which', { lang: language.toUpperCase() })}</span>
            <select
              value={cvId}
              required
              onChange={(event) => {
                setCvId(event.target.value);
                setConflict(false);
                setError(null);
              }}
            >
              <option value="" disabled>
                {t('appCv.choose')}
              </option>
              {candidates.map((cv) => (
                <option key={cv.id} value={cv.id}>
                  {cv.isMaster ? `${cv.name} (${t('appCv.isMain')})` : cv.name}
                </option>
              ))}
            </select>
          </label>
        ) : (
          <label className="app-field">
            <span>{t('cloud.name')}</span>
            <input
              type="text"
              value={name}
              required
              maxLength={200}
              onChange={(event) => {
                setName(event.target.value);
              }}
            />
          </label>
        )}
        <label>
          <input
            type="checkbox"
            checked={main || alreadyMain}
            disabled={alreadyMain}
            onChange={(event) => {
              setMain(event.target.checked);
            }}
          />
          {t('appCv.main', { lang: language.toUpperCase() })}
        </label>
        {(error !== null || cvs.isError) && (
          <p role="alert" className="app-alert">
            {t(errorKey(error ?? cvs.error), { defaultValue: t('error.unknown') })}
          </p>
        )}
        {conflict && (
          <div role="alert" className="app-alert">
            <p>{t('cloud.conflict')}</p>
            <button
              type="button"
              className="btn small"
              disabled={saving}
              onClick={() => void save(true, false)}
            >
              {t('cloud.conflictOverwrite')}
            </button>
          </div>
        )}
        <div className="app-actions">
          <button type="button" className="btn ghost" onClick={onClose}>
            {t('appCv.cancel')}
          </button>
          <button type="submit" className="btn primary" disabled={!ready || saving}>
            {saving ? t('cloud.saving') : t('cloud.save')}
          </button>
          <button type="submit" value="pdf" className="btn" disabled={!ready || saving}>
            {t('appCv.saveAndPdf')}
          </button>
        </div>
      </form>
    </AppDialog>
  );
}
