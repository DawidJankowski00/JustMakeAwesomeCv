import { ACCENTS, createTranslator, FONTS, listTemplates } from '@jmac/cv-engine';
import { useMemo, type CSSProperties } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';

/** Template picker, accent colour and font. */
export function StyleCard() {
  const { t } = useTranslation();
  const settings = useEditorStore((s) => s.cv.settings);
  const updateSettings = useEditorStore((s) => s.updateSettings);
  const templates = useMemo(() => listTemplates(createTranslator('en').t), []);
  const current = templates.find(({ id }) => id === settings.template);
  const label = (id: string, fallback: string) => t(`tpl.${id}.label`, { defaultValue: fallback });
  const description = (id: string, fallback: string) =>
    t(`tpl.${id}.desc`, { defaultValue: fallback });
  const accent = settings.accent.toLowerCase();

  return (
    <div className="card">
      <h2>{t('card.style')}</h2>
      <div className="templates" role="radiogroup" aria-label={t('card.style')}>
        {templates.map(({ id, template }) => (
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
      <div className="row">
        <div className="field">
          <span className="field-label" id="accent-label">
            {t('label.accent')}
          </span>
          <div className="swatches" role="group" aria-labelledby="accent-label">
            {ACCENTS.map((color) => (
              <button
                key={color}
                type="button"
                className={`swatch${color === accent ? ' active' : ''}`}
                style={{ background: color }}
                title={color}
                aria-label={color}
                aria-pressed={color === accent}
                onClick={() => {
                  updateSettings({ accent: color });
                }}
              />
            ))}
            <input
              type="color"
              value={accent}
              title={t('label.accent')}
              aria-label={t('label.accent')}
              onChange={(event) => {
                updateSettings({ accent: event.target.value });
              }}
            />
          </div>
        </div>
        <div className="field">
          <label htmlFor="fontSelect">{t('label.font')}</label>
          <select
            id="fontSelect"
            value={settings.font}
            onChange={(event) => {
              updateSettings({ font: event.target.value });
            }}
          >
            {FONTS.map((font) => (
              <option key={font.id} value={font.id}>
                {font.label}
              </option>
            ))}
          </select>
        </div>
      </div>
    </div>
  );
}
