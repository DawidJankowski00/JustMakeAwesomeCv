import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { buttonClass, inputClass } from '../../shared/ui/styles';
import { FoldCard } from '../../shared/ui/FoldCard';
import { useAiError } from '../../shared/aiErrors';
import { useExtractOffer, type OfferExtraction } from './api';

/** Longest text the API reads (the same as an offer description). */
const MAX_TEXT = 60_000;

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
    <div className="mb-6">
      <FoldCard store="offers" id="new-offer-text" title={t('offer.ai.title')}>
        <p id={`${id}-hint`} className="mt-3 text-sm text-slate-700">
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
          <button
            type="button"
            className={buttonClass}
            disabled={extract.isPending}
            onClick={submit}
          >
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
      </FoldCard>
    </div>
  );
}
