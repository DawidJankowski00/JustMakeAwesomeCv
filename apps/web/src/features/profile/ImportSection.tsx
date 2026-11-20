import { useId, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { inputClass, primaryClass } from '../../shared/ui/styles';
import { useImportCvMaker, type ImportResult } from './api';

/** CVMaker files are small; a larger file is not a CV (or holds a huge photo the library ignores). */
const MAX_BYTES = 5 * 1024 * 1024;

/** The parts of a CVMaker document the library import reads; the rest never leaves the browser. */
const LIBRARY_PARTS = [
  'experience',
  'projects',
  'certifications',
  'education',
  'languages',
  'skills',
] as const;

/**
 * Keeps only what the import uses: the library sections and the CV language (which says whether
 * project descriptions are Polish or English). Personal data, the photo, the summary, interests and
 * the consent clause are not sent.
 */
function libraryPayload(document: Record<string, unknown>): Record<string, unknown> {
  const payload: Record<string, unknown> = {};
  for (const part of LIBRARY_PARTS) {
    if (part in document) {
      payload[part] = document[part];
    }
  }

  const settings = document.settings;
  if (typeof settings === 'object' && settings !== null && 'lang' in settings) {
    payload.settings = { lang: settings.lang };
  }

  return payload;
}

/**
 * Fills the library from a CVMaker JSON file: experience with its bullets, projects, certificates,
 * education, languages and skills. Without "replace" the entries are added to the current library.
 */
export function ImportSection() {
  const { t } = useTranslation();
  const prefix = useId();
  const [file, setFile] = useState<File | null>(null);
  const [replace, setReplace] = useState(false);
  const [error, setError] = useState('');
  const [result, setResult] = useState<ImportResult | null>(null);
  const importer = useImportCvMaker();

  const submit = async (event: SyntheticEvent) => {
    event.preventDefault();
    setError('');
    setResult(null);
    if (!file) {
      setError(t('profile.import.choose'));
      return;
    }

    if (file.size > MAX_BYTES) {
      setError(t('profile.import.tooLarge'));
      return;
    }

    let document: unknown;
    try {
      document = JSON.parse(await file.text());
    } catch {
      setError(t('profile.import.notJson'));
      return;
    }

    if (typeof document !== 'object' || document === null || Array.isArray(document)) {
      setError(t('profile.import.notJson'));
      return;
    }

    if (replace && !window.confirm(t('profile.import.confirmReplace'))) {
      return;
    }

    importer.mutate(
      { document: libraryPayload(document as Record<string, unknown>), replace },
      {
        onSuccess: setResult,
        onError: (failure) => {
          setError(t(errorKey(failure)));
        },
      },
    );
  };

  return (
    <section aria-labelledby="import-title" className="grid max-w-2xl gap-4">
      <h2 id="import-title" className="text-xl font-semibold">
        {t('profile.section.import')}
      </h2>
      <p className="text-slate-700">{t('profile.import.intro')}</p>
      <form
        className="grid gap-4 rounded-xl border border-slate-200 bg-white p-4"
        onSubmit={(event) => {
          void submit(event);
        }}
        noValidate
      >
        <div>
          <label htmlFor={`${prefix}-file`} className="text-sm font-medium">
            {t('profile.import.file')}
          </label>
          <input
            id={`${prefix}-file`}
            type="file"
            accept="application/json,.json"
            className={inputClass}
            onChange={(event) => {
              setFile(event.target.files?.[0] ?? null);
              setResult(null);
              setError('');
            }}
          />
        </div>
        <div className="flex items-start gap-2">
          <input
            id={`${prefix}-replace`}
            type="checkbox"
            className="mt-1 size-4"
            checked={replace}
            aria-describedby={`${prefix}-replace-hint`}
            onChange={(event) => {
              setReplace(event.target.checked);
            }}
          />
          <div>
            <label htmlFor={`${prefix}-replace`} className="text-sm font-medium">
              {t('profile.import.replace')}
            </label>
            <p id={`${prefix}-replace-hint`} className="text-sm text-slate-600">
              {t('profile.import.replaceHint')}
            </p>
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <button type="submit" className={primaryClass} disabled={importer.isPending}>
            {importer.isPending ? t('profile.import.running') : t('profile.import.submit')}
          </button>
          {error && (
            <p role="alert" className="text-red-700">
              {error}
            </p>
          )}
        </div>
      </form>
      <div role="status">
        {result && (
          <div className="rounded-xl border border-emerald-200 bg-emerald-50 p-4">
            <p className="font-semibold">{t('profile.import.done')}</p>
            <ul className="mt-2 list-disc pl-6 text-sm">
              <li>
                {t('profile.import.experiences', { n: result.experiences, b: result.bullets })}
              </li>
              <li>
                {t('profile.import.projects', { n: result.projects, e: result.projectElements })}
              </li>
              <li>
                {t('profile.import.skills', { n: result.skills, c: result.newCatalogSkills })}
              </li>
              <li>
                {t('profile.import.other', {
                  c: result.certifications,
                  e: result.educations,
                  l: result.languages,
                })}
              </li>
            </ul>
          </div>
        )}
      </div>
    </section>
  );
}
