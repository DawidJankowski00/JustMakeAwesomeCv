import { BREAK_SECTIONS } from '@jmac/cv-engine';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';

/** Fit-to-pages and "start on a new page" options. */
export function LayoutCard() {
  const { t } = useTranslation();
  const settings = useEditorStore((s) => s.cv.settings);
  const updateSettings = useEditorStore((s) => s.updateSettings);
  const setBreak = useEditorStore((s) => s.setBreak);

  return (
    <div className="card">
      <h2>{t('card.layout')}</h2>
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
    </div>
  );
}
