import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useAiError } from '../../shared/aiErrors';
import { buttonClass, inputClass, primaryClass } from '../../shared/ui/styles';
import type { Profile } from './api';
import {
  libraryMissingTexts,
  notProposed,
  translateError,
  useSaveTranslations,
  useTranslate,
  type LibraryText,
  type TranslatedText,
} from './translation';

interface Row {
  text: LibraryText;
  /** The proposal as the user left it; null when none was given. */
  translation: string | null;
  /** Why there is no proposal. */
  reason: string | null;
  chosen: boolean;
}

/**
 * Texts of positions and projects in one language only: the AI proposes the other language for all of
 * them at once, the user checks, edits or leaves out each proposal, and only the chosen ones are saved.
 */
export function MissingLanguages({ profile }: { profile: Profile }) {
  const { t } = useTranslation();
  const id = useId();
  const aiError = useAiError();
  const translate = useTranslate();
  const save = useSaveTranslations();
  const [rows, setRows] = useState<Row[] | null>(null);
  const [status, setStatus] = useState<string | null>(null);
  const missing = libraryMissingTexts(profile);

  if (missing.length === 0 && rows === null) {
    return status ? (
      <p role="status" className="mt-6 text-sm text-slate-700">
        {status}
      </p>
    ) : null;
  }

  const placeName = (text: LibraryText) =>
    `${text.heading} — ${t(text.place.label, { n: text.place.n })}`;
  const chosen = rows?.filter((row) => row.chosen && row.translation?.trim()) ?? [];

  const reasonOf = (result: TranslatedText | undefined) => {
    if (!result) {
      return t('profile.translate.none');
    }

    return result.text === null ? notProposed(t, result) : null;
  };

  const start = () => {
    setStatus(t('profile.translate.asking'));
    translate.mutate(missing, {
      onSuccess: (results) => {
        const byKey = new Map(results.map((result) => [result.key, result]));
        setRows(
          missing.map((text) => {
            const result = byKey.get(text.key);
            return {
              text,
              translation: result?.text ?? null,
              reason: reasonOf(result),
              chosen: Boolean(result?.text),
            };
          }),
        );
        const filled = results.filter((result) => result.text !== null).length;
        setStatus(t('profile.translate.done', { filled, total: missing.length }));
      },
      onError: (error) => {
        setStatus(translateError(aiError, t, error));
      },
    });
  };

  const change = (index: number, update: Partial<Row>) => {
    setRows((current) =>
      current ? current.map((row, i) => (i === index ? { ...row, ...update } : row)) : current,
    );
  };

  return (
    <section
      aria-labelledby={`${id}-title`}
      className="mt-6 rounded-xl border border-slate-200 bg-white p-4"
    >
      <h2 id={`${id}-title`} className="text-lg font-semibold">
        {t('profile.translate.title')}
      </h2>
      {rows === null ? (
        <>
          <p className="mt-1 text-sm text-slate-700">
            {t('profile.translate.intro', { n: missing.length })}
          </p>
          <button
            type="button"
            className={`${buttonClass} mt-3`}
            disabled={translate.isPending}
            onClick={start}
          >
            {t('profile.translate.start')}
          </button>
        </>
      ) : (
        <form
          className="mt-3 grid gap-3"
          onSubmit={(event) => {
            event.preventDefault();
            save.mutate(
              chosen.map((row) => ({ text: row.text, translation: row.translation?.trim() ?? '' })),
              {
                onSuccess: (saved) => {
                  setRows(null);
                  setStatus(t('profile.translate.saved', { n: saved }));
                },
                onError: (error) => {
                  setStatus(aiError(error));
                },
              },
            );
          }}
        >
          <p className="text-sm text-slate-700">{t('profile.translate.review')}</p>
          <ul className="grid gap-3">
            {rows.map((row, index) => {
              const rowId = `${id}-${String(index)}`;
              const name = placeName(row.text);
              const to = row.text.from === 'pl' ? 'en' : 'pl';
              return (
                <li key={row.text.key} className="rounded-lg border border-slate-200 p-3">
                  <p className="font-medium">{name}</p>
                  <p className="mt-1 text-sm text-slate-600">
                    {t(`profile.translate.lang.${row.text.from}`)}: {row.text.text}
                  </p>
                  {row.translation === null ? (
                    <p className="mt-1 text-sm text-slate-700">{row.reason}</p>
                  ) : (
                    <div className="mt-2 grid gap-1">
                      <label htmlFor={`${rowId}-text`} className="text-sm">
                        {t('profile.translate.proposal', {
                          lang: t(`profile.translate.lang.${to}`),
                          name,
                        })}
                      </label>
                      <textarea
                        id={`${rowId}-text`}
                        className={inputClass}
                        rows={2}
                        value={row.translation}
                        onChange={(event) => {
                          change(index, { translation: event.target.value });
                        }}
                      />
                      <label className="flex items-center gap-2 text-sm">
                        <input
                          type="checkbox"
                          className="size-4"
                          checked={row.chosen}
                          onChange={(event) => {
                            change(index, { chosen: event.target.checked });
                          }}
                        />
                        {t('profile.translate.use', { name })}
                      </label>
                    </div>
                  )}
                </li>
              );
            })}
          </ul>
          <div className="flex flex-wrap items-center gap-3">
            <button
              type="submit"
              className={primaryClass}
              disabled={chosen.length === 0 || save.isPending}
            >
              {t('profile.translate.saveChosen', { n: chosen.length })}
            </button>
            <button
              type="button"
              className={buttonClass}
              onClick={() => {
                setRows(null);
                setStatus(null);
              }}
            >
              {t('profile.cancel')}
            </button>
          </div>
        </form>
      )}
      <p role="status" className="mt-2 text-sm text-slate-700">
        {status}
      </p>
    </section>
  );
}
