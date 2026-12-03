import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey, newIdempotencyKey } from '../../shared/api';
import { inputClass, primaryClass } from '../../shared/ui/styles';
import { useAiError } from '../../shared/aiErrors';
import {
  useCvChoices,
  useCvContent,
  useOffer,
  useDeleteTailoringDraft,
  useSaveTailoredCv,
  useTailorCv,
  useTailoringDraft,
  useTailoringDrafts,
  type TailoringResponse,
} from './api';
import {
  diffCv,
  mergeCv,
  TAILORED_SECTIONS,
  type EntryDiff,
  type LineDiff,
  type SectionDiff,
  type SectionKey,
} from './tailoringDiff';

type Json = Record<string, unknown>;

const asJson = (value: unknown): Json | null =>
  typeof value === 'object' && value !== null && !Array.isArray(value) ? (value as Json) : null;

function Line({ line }: { line: LineDiff }) {
  const { t } = useTranslation();
  if (line.status === 'added') {
    return (
      <li>
        <ins className="bg-emerald-50 text-emerald-900 no-underline">
          <span className="sr-only">{t('tailor.added')}: </span>+ {line.text}
        </ins>
      </li>
    );
  }

  if (line.status === 'removed') {
    return (
      <li>
        <del className="text-slate-600">
          <span className="sr-only">{t('tailor.removed')}: </span>− {line.text}
        </del>
      </li>
    );
  }

  return <li className="text-slate-800">{line.text}</li>;
}

function Entry({ entry }: { entry: EntryDiff }) {
  const { t } = useTranslation();
  const badge = {
    kept: 'bg-slate-100 text-slate-700',
    added: 'bg-emerald-100 text-emerald-900',
    removed: 'bg-slate-200 text-slate-600 line-through',
  }[entry.status];
  return (
    <li className="rounded-lg border border-slate-200 p-3">
      <p className="font-medium">
        {entry.label}{' '}
        <span className={`ml-1 rounded px-1.5 py-0.5 text-xs ${badge}`}>
          {t(`tailor.entry.${entry.status}`)}
        </span>
      </p>
      {entry.lines.length > 0 && (
        <ul className="mt-2 grid gap-1 text-sm">
          {entry.lines.map((line, index) => (
            <Line key={`${line.status}-${String(index)}`} line={line} />
          ))}
        </ul>
      )}
    </li>
  );
}

function Section({
  diff,
  hasBase,
  keepBase,
  onChoose,
}: {
  diff: SectionDiff;
  hasBase: boolean;
  keepBase: boolean;
  onChoose: (keepBase: boolean) => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const choose = hasBase && diff.changed;

  return (
    <section
      aria-labelledby={`${id}-title`}
      className="grid gap-3 rounded-xl border border-slate-200 bg-white p-4"
    >
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h3 id={`${id}-title`} className="font-semibold">
          {t(`tailor.section.${diff.key}`)}
        </h3>
        {choose ? (
          <fieldset className="flex flex-wrap gap-3 text-sm">
            <legend className="sr-only">
              {t('tailor.chooseFor', { section: t(`tailor.section.${diff.key}`) })}
            </legend>
            <label className="flex items-center gap-1.5">
              <input
                type="radio"
                name={`${id}-choice`}
                checked={!keepBase}
                onChange={() => {
                  onChoose(false);
                }}
              />
              {t('tailor.useTailored')}
            </label>
            <label className="flex items-center gap-1.5">
              <input
                type="radio"
                name={`${id}-choice`}
                checked={keepBase}
                onChange={() => {
                  onChoose(true);
                }}
              />
              {t('tailor.keepBase')}
            </label>
          </fieldset>
        ) : (
          <span className="text-sm text-slate-600">
            {hasBase ? t('tailor.unchanged') : t('tailor.new')}
          </span>
        )}
      </div>

      {diff.before !== undefined && (
        <div className="grid gap-2 text-sm sm:grid-cols-2">
          {hasBase && (
            <div>
              <p className="text-xs font-medium uppercase text-slate-600">{t('tailor.before')}</p>
              <p className="mt-1 whitespace-pre-line text-slate-600">
                {diff.before === '' ? '—' : diff.before}
              </p>
            </div>
          )}
          <div>
            <p className="text-xs font-medium uppercase text-slate-600">{t('tailor.after')}</p>
            <p className="mt-1 whitespace-pre-line">{diff.after === '' ? '—' : diff.after}</p>
          </div>
        </div>
      )}
      {diff.lines && (
        <ul className="grid gap-1 text-sm">
          {diff.lines.map((line, index) => (
            <Line key={`${line.status}-${String(index)}`} line={line} />
          ))}
        </ul>
      )}
      {hasBase && diff.reordered && (
        <p className="text-sm text-slate-700">{t('tailor.reordered')}</p>
      )}
      {diff.entries &&
        (diff.entries.length > 0 ? (
          <ul className="grid gap-2">
            {diff.entries.map((entry) => (
              <Entry key={entry.id} entry={entry} />
            ))}
          </ul>
        ) : (
          <p className="text-sm text-slate-600">{t('tailor.empty')}</p>
        ))}
    </section>
  );
}

function Match({ result }: { result: TailoringResponse }) {
  const { t } = useTranslation();
  const match = result.match;
  if (!match) {
    return null;
  }

  const list = (key: string, names: string[]) =>
    names.length > 0 && (
      <p className="text-sm">
        <span className="font-medium">{t(key)}:</span> {names.join(', ')}
      </p>
    );

  return (
    <section
      aria-labelledby="match-title"
      className="grid gap-2 rounded-xl border border-slate-200 bg-white p-4"
    >
      <h2 id="match-title" tabIndex={-1} className="text-lg font-semibold">
        {match.score === null
          ? t('tailor.match.noSkills')
          : t('tailor.match.score', { score: match.score })}
      </h2>
      {list('tailor.match.matched', match.matched)}
      {list('tailor.match.missing', match.missing)}
      {list('tailor.match.niceToHaveMissing', match.niceToHaveMissing)}
    </section>
  );
}

/**
 * Tailor a CV to the offer: the AI proposes facts from the profile library, the page shows what changes
 * against the base CV section by section, and the user keeps the tailored or the base version of each
 * before saving the result as a new CV.
 */
export function TailorPage({
  offerId,
  draftId = null,
}: {
  offerId: string;
  draftId?: string | null;
}) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const id = useId();
  const offer = useOffer(offerId);
  const cvs = useCvChoices();
  const tailor = useTailorCv(offerId);
  const save = useSaveTailoredCv();
  const drafts = useTailoringDrafts(offerId);
  const removeDraft = useDeleteTailoringDraft(offerId);
  // A draft Claude prepared: opened from its link, or chosen from the list on this page.
  const [openDraftId, setOpenDraftId] = useState<string | null>(draftId);
  const draft = useTailoringDraft(openDraftId);
  const aiError = useAiError();
  const [baseCvId, setBaseCvId] = useState('');
  const [language, setLanguage] = useState<'' | 'pl' | 'en'>('');
  const [keepBase, setKeepBase] = useState<ReadonlySet<SectionKey>>(new Set());
  // Null until the user types a name: the offer's title and company then.
  const [name, setName] = useState<string | null>(null);
  const saveKey = useRef<string | null>(null);
  const results = useRef<HTMLDivElement>(null);

  // A new proposal replaces the previous one (a new request clears the old data while it runs); an open draft wins.
  const result = openDraftId ? draft.data?.tailoring : tailor.data;
  const base = useCvContent(result?.baseCvId ?? null);
  const hasBaseCv = Boolean(result?.baseCvId);
  const baseContent = hasBaseCv ? asJson(base.data?.content) : null;
  const tailored = asJson(result?.content) ?? {};
  const diffs = result ? diffCv(baseContent, tailored) : [];
  const waitingForBase = hasBaseCv && base.isPending;
  // Without the base CV the choices cannot be shown or applied, so nothing is compared or saved.
  const baseFailed = hasBaseCv && base.isError;
  const baseReady = !hasBaseCv || base.isSuccess;

  // Move to the proposal once it is ready, so keyboard and screen-reader users land on it.
  useEffect(() => {
    if (result) {
      results.current?.querySelector<HTMLElement>('h2[tabindex="-1"]')?.focus();
    }
  }, [result]);

  const offerDetails = offer.data?.data;
  const currentName =
    name ??
    (offerDetails ? `${offerDetails.title} — ${offerDetails.company}` : t('tailor.defaultName'));

  const openDraft = (chosen: string | null) => {
    setKeepBase(new Set());
    saveKey.current = null;
    setName(null);
    setOpenDraftId(chosen);
  };

  const propose = () => {
    setOpenDraftId(null);
    setKeepBase(new Set());
    saveKey.current = null;
    tailor.mutate(
      { baseCvId: baseCvId || null, language: language || null },
      {
        onSuccess: () => {
          setName(null);
        },
      },
    );
  };

  const submit = () => {
    if (!result || !baseReady || !currentName.trim()) {
      return;
    }

    saveKey.current ??= newIdempotencyKey();
    save.mutate(
      {
        name: currentName.trim(),
        content: mergeCv(baseContent, tailored, keepBase),
        offerId,
        key: saveKey.current,
      },
      {
        onSuccess: (cv) => {
          // An approved draft is saved as this CV: it no longer waits (if removing it fails, it stays in the list).
          if (openDraftId) {
            removeDraft.mutate(openDraftId);
          }

          void navigate({ to: '/editor/$cvId', params: { cvId: cv.id } });
        },
      },
    );
  };

  const details = offer.data?.data;
  const profileEmpty = tailor.error instanceof ApiError && tailor.error.code === 'profile_empty';
  const waitingDrafts = drafts.data ?? [];
  const dateFormat = new Intl.DateTimeFormat(i18n.language, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

  if (offer.isError) {
    return (
      <div role="alert" className="rounded-md bg-red-50 p-4 text-red-800">
        <p>{t(errorKey(offer.error), { defaultValue: t('error.unknown') })}</p>
        <Link to="/offers" className="mt-3 inline-block underline">
          {t('offer.back')}
        </Link>
      </div>
    );
  }

  return (
    <>
      <Link to="/offers/$offerId" params={{ offerId }} className="text-sm text-blue-700 underline">
        ← {t('tailor.back')}
      </Link>
      <h1 className="mt-2 text-3xl font-bold">{t('tailor.title')}</h1>
      {details && (
        <p className="mt-1 text-lg text-slate-700">
          {details.title} — {details.company}
        </p>
      )}
      <p className="mt-2 max-w-3xl text-slate-700">{t('tailor.intro')}</p>

      <form
        className="mt-6 flex flex-wrap items-end gap-4 rounded-xl border border-slate-200 bg-white p-4"
        onSubmit={(event) => {
          event.preventDefault();
          propose();
        }}
      >
        <div>
          <label htmlFor={`${id}-base`} className="text-sm font-medium">
            {t('tailor.base')}
          </label>
          <select
            id={`${id}-base`}
            className={inputClass}
            value={baseCvId}
            onChange={(event) => {
              setBaseCvId(event.target.value);
            }}
          >
            <option value="">{t('tailor.baseMain')}</option>
            {(cvs.data ?? []).map((cv) => (
              <option key={cv.id} value={cv.id}>
                {cv.name} ({cv.language.toUpperCase()})
              </option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor={`${id}-language`} className="text-sm font-medium">
            {t('tailor.language')}
          </label>
          <select
            id={`${id}-language`}
            className={inputClass}
            value={language}
            onChange={(event) => {
              setLanguage(event.target.value as '' | 'pl' | 'en');
            }}
          >
            <option value="">{t('tailor.languageAuto')}</option>
            <option value="pl">{t('cvs.lang.pl')}</option>
            <option value="en">{t('cvs.lang.en')}</option>
          </select>
        </div>
        <button type="submit" className={primaryClass} disabled={tailor.isPending}>
          {result ? t('tailor.proposeAgain') : t('tailor.propose')}
        </button>
      </form>

      {waitingDrafts.length > 0 && (
        <section
          aria-labelledby={`${id}-drafts`}
          className="mt-4 grid gap-2 rounded-xl border border-blue-200 bg-blue-50 p-4"
        >
          <h2 id={`${id}-drafts`} className="font-semibold">
            {t('tailor.drafts.title')}
          </h2>
          <p className="text-sm text-slate-700">{t('tailor.drafts.hint')}</p>
          <ul className="grid gap-2">
            {waitingDrafts.map((waiting) => (
              <li key={waiting.id} className="flex flex-wrap items-center gap-3 text-sm">
                <span>
                  {t('tailor.drafts.item', {
                    date: dateFormat.format(new Date(waiting.createdAt)),
                    language: waiting.language.toUpperCase(),
                  })}
                </span>
                {openDraftId === waiting.id ? (
                  <span className="font-medium">{t('tailor.drafts.shown')}</span>
                ) : (
                  <button
                    type="button"
                    className="underline"
                    onClick={() => {
                      openDraft(waiting.id);
                    }}
                  >
                    {t('tailor.drafts.open')}
                  </button>
                )}
                <button
                  type="button"
                  className="text-red-700 underline"
                  disabled={removeDraft.isPending}
                  onClick={() => {
                    removeDraft.mutate(waiting.id, {
                      onSuccess: () => {
                        if (openDraftId === waiting.id) {
                          openDraft(null);
                        }
                      },
                    });
                  }}
                >
                  {t('tailor.drafts.discard')}
                </button>
              </li>
            ))}
          </ul>
        </section>
      )}
      {openDraftId && draft.isError && (
        <div role="alert" className="mt-4 rounded-md bg-red-50 p-3 text-red-800">
          <p>{t('tailor.drafts.error')}</p>
        </div>
      )}

      <div role="status" className="mt-4">
        {tailor.isPending || (openDraftId && draft.isPending) ? (
          <p>{t('tailor.running')}</p>
        ) : (
          result && <p className="sr-only">{t('tailor.ready')}</p>
        )}
      </div>
      {tailor.isError && (
        <div role="alert" className="mt-4 rounded-md bg-red-50 p-3 text-red-800">
          <p>{aiError(tailor.error)}</p>
          {profileEmpty && (
            <Link to="/profile" className="mt-1 inline-block underline">
              {t('tailor.goToProfile')}
            </Link>
          )}
        </div>
      )}

      {result && (
        <div ref={results} className="mt-6 grid gap-6">
          <Match result={result} />

          {result.warnings.length > 0 && (
            <section
              aria-labelledby="warnings-title"
              className="rounded-xl border border-amber-300 bg-amber-50 p-4"
            >
              <h2 id="warnings-title" className="font-semibold">
                {t('tailor.warnings')}
              </h2>
              <ul className="mt-2 grid gap-1 text-sm">
                {result.warnings.map((warning) => (
                  <li key={`${warning.field}-${warning.text}`}>
                    {t('tailor.warning', {
                      text: warning.text,
                      technologies: warning.technologies.join(', '),
                    })}
                  </li>
                ))}
              </ul>
            </section>
          )}

          {result.selection.notes.length > 0 && (
            <section
              aria-labelledby="notes-title"
              className="rounded-xl border border-slate-200 bg-white p-4"
            >
              <h2 id="notes-title" className="font-semibold">
                {t('tailor.notes')}
              </h2>
              <ul className="mt-2 list-disc pl-6 text-sm">
                {result.selection.notes.map((note) => (
                  <li key={note}>{note}</li>
                ))}
              </ul>
            </section>
          )}

          <section aria-labelledby="changes-title" className="grid gap-3">
            <h2 id="changes-title" tabIndex={-1} className="text-xl font-semibold">
              {t('tailor.changes')}
            </h2>
            {baseFailed ? (
              <div role="alert" className="rounded-md bg-red-50 p-3 text-red-800">
                <p>{t('tailor.baseError')}</p>
                <button
                  type="button"
                  className="mt-1 underline"
                  onClick={() => void base.refetch()}
                >
                  {t('cvs.retry')}
                </button>
              </div>
            ) : waitingForBase ? (
              <p>{t('cvs.loading')}</p>
            ) : (
              <p className="text-sm text-slate-700">
                {baseContent ? t('tailor.changesHint') : t('tailor.noBase')}
              </p>
            )}
            {baseReady &&
              TAILORED_SECTIONS.map((key) => {
                const diff = diffs.find((section) => section.key === key);
                return diff ? (
                  <Section
                    key={key}
                    diff={diff}
                    hasBase={baseContent !== null}
                    keepBase={keepBase.has(key)}
                    onChoose={(keep) => {
                      saveKey.current = null;
                      setKeepBase((current) => {
                        const next = new Set(current);
                        if (keep) {
                          next.add(key);
                        } else {
                          next.delete(key);
                        }

                        return next;
                      });
                    }}
                  />
                ) : null;
              })}
          </section>

          <form
            className="flex flex-wrap items-end gap-4 rounded-xl border border-slate-200 bg-white p-4"
            onSubmit={(event) => {
              event.preventDefault();
              submit();
            }}
          >
            <div className="min-w-64 flex-1">
              <label htmlFor={`${id}-name`} className="text-sm font-medium">
                {t('tailor.name')}
              </label>
              <input
                id={`${id}-name`}
                className={inputClass}
                value={currentName}
                maxLength={200}
                required
                onChange={(event) => {
                  saveKey.current = null;
                  setName(event.target.value);
                }}
              />
            </div>
            <button
              type="submit"
              className={primaryClass}
              disabled={save.isPending || !baseReady || !currentName.trim()}
            >
              {t('tailor.save')}
            </button>
            {save.isError && (
              <p role="alert" className="text-red-700">
                {aiError(save.error)}
              </p>
            )}
          </form>
        </div>
      )}
      {!result && !tailor.isPending && !tailor.isError && (
        <p className="mt-4 text-sm text-slate-600">{t('tailor.hint')}</p>
      )}
    </>
  );
}

/** Route component of /offers/$offerId/tailor (?draft= opens a CV draft Claude prepared). */
export function TailorRoute() {
  const { offerId } = useParams({ strict: false });
  const { draft } = useSearch({ strict: false });
  return offerId ? <TailorPage key={offerId} offerId={offerId} draftId={draft ?? null} /> : null;
}
