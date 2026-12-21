import type { Personal } from '@jmac/cv-engine';
import { useId, type ChangeEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';
import { FoldCard } from './FoldCard';

const MAX_PHOTO_SIZE = 400;

/** Crops the image to a square and scales it down so it fits comfortably in browser storage. */
async function toSquareJpeg(file: File): Promise<string> {
  const bitmap = await createImageBitmap(file);
  const size = Math.min(bitmap.width, bitmap.height);
  const out = Math.min(MAX_PHOTO_SIZE, size);
  const canvas = document.createElement('canvas');
  canvas.width = out;
  canvas.height = out;
  const context = canvas.getContext('2d');
  if (!context) {
    throw new Error('Canvas is not available.');
  }

  context.drawImage(
    bitmap,
    (bitmap.width - size) / 2,
    (bitmap.height - size) / 2,
    size,
    size,
    0,
    0,
    out,
    out,
  );
  bitmap.close();
  return canvas.toDataURL('image/jpeg', 0.85);
}

type TextField = Exclude<keyof Personal, 'photo'>;

const FIELDS: {
  key: TextField;
  label: string;
  ph?: string;
  placeholder?: string;
  type?: string;
}[][] = [
  [
    { key: 'fullName', label: 'f.fullName', ph: 'ph.fullName' },
    { key: 'title', label: 'f.title', ph: 'ph.title' },
  ],
  [
    { key: 'email', label: 'f.email', placeholder: 'jane@example.com', type: 'email' },
    { key: 'phone', label: 'f.phone', placeholder: '+48 600 123 456', type: 'tel' },
  ],
  [
    { key: 'location', label: 'f.location', ph: 'ph.location' },
    { key: 'website', label: 'f.website', placeholder: 'janedoe.dev' },
  ],
  [
    { key: 'linkedin', label: 'f.linkedin', placeholder: 'linkedin.com/in/janedoe' },
    { key: 'github', label: 'f.github', placeholder: 'github.com/janedoe' },
  ],
];

/** Personal details and photo. */
export function PersonalCard() {
  const { t } = useTranslation();
  const personal = useEditorStore((s) => s.cv.personal);
  const setPath = useEditorStore((s) => s.setPath);
  const idPrefix = useId();

  const onPhoto = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file?.type.startsWith('image/')) {
      return;
    }

    void toSquareJpeg(file).then(
      (dataUrl) => {
        setPath('personal.photo', dataUrl);
      },
      () => {
        // Unreadable image: keep the current photo.
      },
    );
  };

  return (
    <FoldCard
      id="personal"
      title={t('card.personal')}
      filled={Object.values(personal).some((value) => value !== '')}
    >
      <div className="photo-row" data-cv-field="personal.photo">
        <div
          className="photo-preview"
          style={personal.photo ? { backgroundImage: `url("${personal.photo}")` } : undefined}
          role="img"
          aria-label={t('btn.uploadPhoto')}
        >
          {!personal.photo && <span>Photo</span>}
        </div>
        <div className="photo-actions">
          <label className="btn small">
            <span>{t('btn.uploadPhoto')}</span>
            <input type="file" accept="image/*" className="sr-only" onChange={onPhoto} />
          </label>
          <button
            type="button"
            className="btn small ghost"
            disabled={!personal.photo}
            onClick={() => {
              setPath('personal.photo', '');
            }}
          >
            {t('btn.remove')}
          </button>
          <small className="hint">{t('hint.photo')}</small>
        </div>
      </div>
      {FIELDS.map((row) => (
        <div className="row" key={row[0]?.key}>
          {row.map((field) => (
            <div className="field" key={field.key}>
              <label htmlFor={`${idPrefix}-${field.key}`}>{t(field.label)}</label>
              <input
                id={`${idPrefix}-${field.key}`}
                data-cv-field={`personal.${field.key}`}
                type={field.type ?? 'text'}
                value={personal[field.key]}
                placeholder={field.ph ? t(field.ph) : field.placeholder}
                onChange={(event) => {
                  setPath(`personal.${field.key}`, event.target.value);
                }}
              />
            </div>
          ))}
        </div>
      ))}
    </FoldCard>
  );
}
