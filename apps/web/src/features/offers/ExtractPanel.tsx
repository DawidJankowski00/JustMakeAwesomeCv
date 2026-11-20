import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from '../../shared/api';
import { buttonClass, inputClass } from '../../shared/ui/styles';
import { useExtractOffer, type OfferExtraction } from './api';

/** Longest text the API reads (the same as an offer description). */
const MAX_TEXT = 60_000;

/** The message of a failed extraction, with when to try again where the API says so. */
function useAiError() {
  const { t, i18n } = useTranslation();
  const time = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

  return (error: unknown) => {
    if (error instanceof ApiError) {
      const details = error.problem as Record<string, unknown>;
      if (error.code === 'ai_quota_exhausted') {
        const at = typeof details.availableAt === 'string' ? new Date(details.availableAt) : null;
        return t(
          details.scope === 'provider'
            ? 'error.ai_quota_exhausted_provider'
            : 'error.ai_quota_exhausted',
          { time: at && !Number.isNaN(at.getTime()) ? time.format(at) : '—' },
        );
      }

      if (error.code === 'ai_busy' || error.code === 'rate_limited') {
        const seconds = typeof details.retryAfter === 'number' ? details.retryAfter : 60;
        return t(`error.${error.code}`, { seconds });
      }
    }

    return t(errorKey(error), { defaultValue: t('error.unknown') });
  };
}

interface ExtractPanelProps {
  /** The offer link already in the form, sent as context (the server never fetches it). */
  url: string;
  /** Called with the extraction; returns how many form fields it filled. */
  onExtracted: (extraction: OfferExtraction, text: string) => number;
}

/**
 * Pasted offer text → the form, with AI. The text is only sent to the API; the result fills empty
 * fields and the user checks everything before saving.
 */
export function ExtractPanel({ url, onExtracted }: ExtractPanelProps) {
  const { t } = useTranslation();
  const id = useId();
  const extract = useExtractOffer();
  const aiError = useAiError();
  const [text, setText] = useState('');
  const [message, setMessage] = useState('');
  const [skills, setSkills] = useState<string[]>([]);

  const submit = () => {
    if (!text.trim()) {
      setMessage(t('offer.ai.empty'));
      return;
    }

    setMessage('');
    setSkills([]);
    extract.mutate(
      { text, url: url.trim() ? url.trim() : null },
      {
        onSuccess: (extraction) => {
          const filled = onExtracted(extraction, text);
          setMessage(filled > 0 ? t('offer.ai.done', { n: filled }) : t('offer.ai.nothing'));
          setSkills(
            [...extraction.requiredSkills, ...extraction.niceToHaveSkills].map(
              (skill) => skill.catalogName ?? skill.name,
            ),
          );
        },
        onError: (error) => {
          setMessage(aiError(error));
        },
      },
    );
  };

  return (
    <section
      aria-labelledby={`${id}-title`}
      className="mb-6 rounded-xl border border-indigo-200 bg-indigo-50 p-4"
    >
      <h2 id={`${id}-title`} className="font-semibold">
        {t('offer.ai.title')}
      </h2>
      <p id={`${id}-hint`} className="mt-1 text-sm text-slate-700">
        {t('offer.ai.hint')}
      </p>
      <label htmlFor={`${id}-text`} className="mt-3 block text-sm font-medium">
        {t('offer.ai.text')}
      </label>
      <textarea
        id={`${id}-text`}
        className={inputClass}
        rows={6}
        maxLength={MAX_TEXT}
        value={text}
        aria-describedby={`${id}-hint`}
        onChange={(event) => {
          setText(event.target.value);
        }}
      />
      <div className="mt-3 flex flex-wrap items-center gap-3">
        <button type="button" className={buttonClass} disabled={extract.isPending} onClick={submit}>
          {extract.isPending ? t('offer.ai.running') : t('offer.ai.submit')}
        </button>
        <p role="status" className="text-sm text-slate-800">
          {message}
        </p>
      </div>
      {skills.length > 0 && (
        <p className="mt-2 text-sm text-slate-700">
          {t('offer.ai.skills', { skills: skills.join(', ') })}
        </p>
      )}
    </section>
  );
}
