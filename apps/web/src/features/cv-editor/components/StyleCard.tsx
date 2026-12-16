import { createTranslator, listTemplates } from '@jmac/cv-engine';
import { useMemo, useState, type CSSProperties } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';

/** The templates shown before the user asks for all of them: a general one, one for recruitment systems and two plain ones. */
const SUGGESTED = ['awesome', 'ats', 'modern', 'classic'];

/** Template picker: the chosen template and a few suggestions, or all of them. */
export function StyleCard() {
  const { t } = useTranslation();
  const settings = useEditorStore((s) => s.cv.settings);
  const updateSettings = useEditorStore((s) => s.updateSettings);
  const templates = useMemo(() => listTemplates(createTranslator('en').t), []);
  const current = templates.find(({ id }) => id === settings.template);
  const label = (id: string, fallback: string) => t(`tpl.${id}.label`, { defaultValue: fallback });
  const description = (id: string, fallback: string) =>
    t(`tpl.${id}.desc`, { defaultValue: fallback });
  const [all, setAll] = useState(false);
  // As many as fit in one row; the chosen one comes first when it is not a suggestion.
  const few = SUGGESTED.includes(settings.template)
    ? SUGGESTED
    : [settings.template, ...SUGGESTED.slice(0, -1)];
  const shown = all
    ? templates
    : few.flatMap((id) => templates.find((template) => template.id === id) ?? []);

  return (
    <div className="card">
      <h2>{t('card.style')}</h2>
      <div className="templates" role="radiogroup" aria-label={t('card.style')}>
        {shown.map(({ id, template }) => (
          <button
            key={id}
            type="button"
            role="radio"
            aria-checked={id === settings.template}
            className={`tpl-option${id === settings.template ? ' active' : ''}`}
            title={description(id, template.desc)}
            aria-label={label(id, template.label)}
            onClick={() => {
              updateSettings({ template: id });
            }}
          >
            <div
              className="tpl-thumb"
              style={{ '--thumb-accent': settings.accent } as CSSProperties}
              // Static markup of the built-in miniatures (no user data).
              dangerouslySetInnerHTML={{
                __html:
                  template.thumb +
                  (template.badge
                    ? `<b class="tpl-badge ${template.badge.toLowerCase()}">${template.badge}</b>`
                    : ''),
              }}
            />
            {label(id, template.label)}
          </button>
        ))}
      </div>
      <p className="hint tpl-desc">
        {current ? description(current.id, current.template.desc) : ''}
      </p>
      <button
        type="button"
        className="btn small"
        aria-expanded={all}
        onClick={() => {
          setAll(!all);
        }}
      >
        {all ? t('editor.fewerTemplates') : t('editor.allTemplates', { n: templates.length })}
      </button>
    </div>
  );
}
