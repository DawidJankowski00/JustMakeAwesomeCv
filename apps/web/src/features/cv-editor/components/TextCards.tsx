import { createTranslator, mergeSkills, stacks } from '@jmac/cv-engine';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';
import { FoldCard } from './FoldCard';

export function SummaryCard() {
  const { t } = useTranslation();
  const summary = useEditorStore((s) => s.cv.summary);
  const setPath = useEditorStore((s) => s.setPath);
  const id = useId();

  return (
    <FoldCard id="summary" title={t('card.summary')} titleId={id} filled={summary.trim() !== ''}>
      <div className="field">
        <textarea
          aria-labelledby={id}
          data-cv-field="summary"
          rows={4}
          value={summary}
          placeholder={t('ph.summary')}
          onChange={(event) => {
            setPath('summary', event.target.value);
          }}
        />
      </div>
    </FoldCard>
  );
}

/** Skills text with tech-stack presets merged in as "Category: a, b" lines. */
export function SkillsCard() {
  const { t } = useTranslation();
  const skills = useEditorStore((s) => s.cv.skills);
  const lang = useEditorStore((s) => s.cv.settings.lang);
  const setPath = useEditorStore((s) => s.setPath);
  const showToast = useEditorStore((s) => s.showToast);
  const [added, setAdded] = useState<string | null>(null);
  const id = useId();

  return (
    <FoldCard id="skills" title={t('card.skills')} filled={skills.trim() !== ''}>
      <div className="field">
        <span className="field-label">{t('stacks.title')}</span>
        <div className="presets">
          {stacks.map((stack) => (
            <button
              key={stack.id}
              type="button"
              className={`preset${added === stack.id ? ' added' : ''}`}
              title={[...new Set(Object.values(stack.groups).flat())].join(', ')}
              onClick={() => {
                setPath('skills', mergeSkills(skills, stack.groups, createTranslator(lang).t));
                setAdded(stack.id);
                setTimeout(() => {
                  setAdded((current) => (current === stack.id ? null : current));
                }, 900);
                showToast(t('stacks.added', { name: stack.name }));
              }}
            >
              {stack.name}
            </button>
          ))}
        </div>
        <small className="hint">{t('stacks.hint')}</small>
      </div>
      <div className="field">
        <label htmlFor={id}>{t('label.skills')}</label>
        <textarea
          id={id}
          data-cv-field="skills"
          rows={6}
          value={skills}
          placeholder={t('ph.skills')}
          onChange={(event) => {
            setPath('skills', event.target.value);
          }}
        />
        {/* Static markup from the built-in dictionary (<code> only). */}
        <small className="hint" dangerouslySetInnerHTML={{ __html: t('hint.skills') }} />
      </div>
    </FoldCard>
  );
}

export function InterestsCard() {
  const { t } = useTranslation();
  const interests = useEditorStore((s) => s.cv.interests);
  const setPath = useEditorStore((s) => s.setPath);
  const id = useId();

  return (
    <FoldCard id="interests" title={t('card.interests')} optional filled={interests.trim() !== ''}>
      <div className="field">
        <label htmlFor={id}>{t('label.interests')}</label>
        <input
          id={id}
          data-cv-field="interests"
          value={interests}
          placeholder={t('ph.interests')}
          onChange={(event) => {
            setPath('interests', event.target.value);
          }}
        />
      </div>
    </FoldCard>
  );
}

export function ExtraCard() {
  const { t } = useTranslation();
  const extra = useEditorStore((s) => s.cv.extra);
  const setPath = useEditorStore((s) => s.setPath);
  const id = useId();

  return (
    <FoldCard
      id="extra"
      title={t('card.extra')}
      optional
      filled={extra.disability || extra.disabilityDegree !== '' || extra.other.trim() !== ''}
    >
      <label className="check">
        <input
          type="checkbox"
          data-cv-field="extra.disability"
          checked={extra.disability}
          onChange={(event) => {
            setPath('extra.disability', event.target.checked);
          }}
        />
        <span>{t('label.disability')}</span>
      </label>
      <div className="field">
        <label htmlFor={`${id}-degree`}>{t('label.disDegree')}</label>
        <select
          id={`${id}-degree`}
          data-cv-field="extra.disabilityDegree"
          value={extra.disabilityDegree}
          onChange={(event) => {
            setPath('extra.disabilityDegree', event.target.value);
          }}
        >
          <option value="">{t('deg.none')}</option>
          <option value="light">{t('deg.light')}</option>
          <option value="moderate">{t('deg.moderate')}</option>
          <option value="severe">{t('deg.severe')}</option>
        </select>
        <small className="hint">{t('hint.disability')}</small>
      </div>
      <div className="field">
        <label htmlFor={`${id}-other`}>{t('label.other')}</label>
        <textarea
          id={`${id}-other`}
          data-cv-field="extra.other"
          rows={2}
          value={extra.other}
          placeholder={t('ph.other')}
          onChange={(event) => {
            setPath('extra.other', event.target.value);
          }}
        />
      </div>
    </FoldCard>
  );
}

export function ConsentCard() {
  const { t } = useTranslation();
  const consent = useEditorStore((s) => s.cv.consent);
  const setPath = useEditorStore((s) => s.setPath);
  const id = useId();

  return (
    <FoldCard
      id="consent"
      title={t('card.consent')}
      titleId={id}
      optional
      filled={consent.trim() !== ''}
    >
      <div className="field">
        <textarea
          aria-labelledby={id}
          data-cv-field="consent"
          rows={3}
          value={consent}
          onChange={(event) => {
            setPath('consent', event.target.value);
          }}
        />
        <small className="hint">{t('hint.consent')}</small>
      </div>
      <button
        type="button"
        className="btn small"
        onClick={() => {
          setPath('consent', t('consent.text'));
        }}
      >
        {t('btn.consent')}
      </button>
    </FoldCard>
  );
}
