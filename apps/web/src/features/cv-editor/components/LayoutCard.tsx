import { ACCENTS, BREAK_SECTIONS, FONTS } from '@jmac/cv-engine';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';
import { FoldCard } from './FoldCard';

/** How the CV looks besides its template: colour, font, number of pages and sections that start on a new page. */
export function LayoutCard() {
  const { t } = useTranslation();
  const settings = useEditorStore((s) => s.cv.settings);
  const updateSettings = useEditorStore((s) => s.updateSettings);
  const setBreak = useEditorStore((s) => s.setBreak);

  const accent = settings.accent.toLowerCase();

  return (
    <FoldCard id="look" title={t('editor.look')} optional>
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
      <div className="field">
        <label htmlFor="fitSelect">{t('label.fit')}</label>
        <select
          id="fitSelect"
          value={String(Number(settings.fit) || 0)}
          onChange={(event) => {
            updateSettings({ fit: Number(event.target.value) });
          }}
        >
          <option value="0">{t('fit.off')}</option>
          <option value="1">{t('fit.1')}</option>
          <option value="2">{t('fit.2')}</option>
        </select>
        <small className="hint">{t('hint.fit')}</small>
      </div>
      <fieldset className="field" style={{ border: 0, padding: 0, margin: '0 0 10px' }}>
        <legend className="field-label">{t('label.breaks')}</legend>
        <div className="break-list">
          {BREAK_SECTIONS.map((section) => (
            <label key={section} className="check">
              <input
                type="checkbox"
                checked={Boolean(settings.breaks[section])}
                onChange={(event) => {
                  setBreak(section, event.target.checked);
                }}
              />
              <span>{t(`sec.${section}`)}</span>
            </label>
          ))}
        </div>
        <small className="hint">{t('hint.breaks')}</small>
      </fieldset>
    </FoldCard>
  );
}
