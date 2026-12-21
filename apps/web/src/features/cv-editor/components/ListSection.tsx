import { mergeList, stacks, type ListDef } from '@jmac/cv-engine';
import { useEffect, useId, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';
import { FoldCard } from './FoldCard';

/** Sections every CV has; the others start folded while they are empty. */
const NEEDED = new Set<ListDef['key']>(['experience', 'education']);

/** A repeatable section (experience, education, projects, certifications, languages). */
export function ListSection({ def }: { def: ListDef }) {
  const { t } = useTranslation();
  const items = useEditorStore((s) => s.cv[def.key]);
  const { addItem, removeItem, moveItem, setItemField } = useEditorStore.getState();
  const idPrefix = useId();
  const focusLast = useRef(false);
  const card = useRef<HTMLElement>(null);

  useEffect(() => {
    if (focusLast.current) {
      focusLast.current = false;
      const entries = card.current?.querySelectorAll('.entry');
      entries?.[entries.length - 1]?.querySelector<HTMLElement>('input, textarea, select')?.focus();
    }
  }, [items.length]);

  const filled = items.filter((item) =>
    Object.values(item).some((value) => typeof value === 'string' && value.trim() !== ''),
  ).length;

  return (
    <FoldCard
      ref={card}
      id={def.key}
      title={t(`list.${def.key}`)}
      optional={!NEEDED.has(def.key)}
      filled={filled > 0}
      note={String(filled)}
    >
      {items.length === 0 && <p className="empty">{t('empty')}</p>}
      {items.map((item, index) => {
        const entryLabel = `${t(`list.${def.key}.item`)} ${String(index + 1)}`;
        return (
          // Entries have no stable ID in the CVMaker schema; the index is their identity.
          <div
            className="entry"
            key={index}
            role="group"
            aria-label={entryLabel}
            data-cv-field={`${def.key}.${String(index)}`}
          >
            <div className="entry-head">
              <span>{entryLabel}</span>
              <div className="entry-tools">
                <button
                  type="button"
                  className="icon-btn"
                  title={t('move.up')}
                  aria-label={`${t('move.up')}: ${entryLabel}`}
                  disabled={index === 0}
                  onClick={() => {
                    moveItem(def.key, index, -1);
                  }}
                >
                  ↑
                </button>
                <button
                  type="button"
                  className="icon-btn"
                  title={t('move.down')}
                  aria-label={`${t('move.down')}: ${entryLabel}`}
                  disabled={index === items.length - 1}
                  onClick={() => {
                    moveItem(def.key, index, 1);
                  }}
                >
                  ↓
                </button>
                <button
                  type="button"
                  className="icon-btn del"
                  title={t('remove')}
                  aria-label={`${t('remove')}: ${entryLabel}`}
                  onClick={() => {
                    removeItem(def.key, index);
                  }}
                >
                  ✕
                </button>
              </div>
            </div>
            <div className="row">
              {def.fields.map((field) => {
                const id = `${idPrefix}-${String(index)}-${field.key}`;
                const value = item[field.key];
                const text = typeof value === 'string' ? value : '';
                const placeholder = field.ph ? t(field.ph) : field.placeholder;
                const onText = (next: string) => {
                  setItemField(def.key, index, field.key, next);
                };

                if (field.type === 'check') {
                  return (
                    <label key={field.key} className="check full">
                      <input
                        type="checkbox"
                        data-cv-field={`${def.key}.${String(index)}.${field.key}`}
                        checked={Boolean(value)}
                        onChange={(event) => {
                          setItemField(def.key, index, field.key, event.target.checked);
                        }}
                      />
                      <span>{t(field.label)}</span>
                    </label>
                  );
                }

                let input;
                if (field.type === 'textarea') {
                  input = (
                    <textarea
                      id={id}
                      data-cv-field={`${def.key}.${String(index)}.${field.key}`}
                      rows={3}
                      value={text}
                      placeholder={placeholder}
                      onChange={(event) => {
                        onText(event.target.value);
                      }}
                    />
                  );
                } else if (field.type === 'select') {
                  input = (
                    <select
                      id={id}
                      data-cv-field={`${def.key}.${String(index)}.${field.key}`}
                      value={text}
                      onChange={(event) => {
                        onText(event.target.value);
                      }}
                    >
                      {(field.options ?? []).map((option) => (
                        <option key={option} value={option}>
                          {option ? t(`level.${option}`, { defaultValue: option }) : '—'}
                        </option>
                      ))}
                    </select>
                  );
                } else {
                  input = (
                    <input
                      id={id}
                      data-cv-field={`${def.key}.${String(index)}.${field.key}`}
                      value={text}
                      placeholder={placeholder}
                      onChange={(event) => {
                        onText(event.target.value);
                      }}
                    />
                  );
                }

                if (field.presets) {
                  input = (
                    <div className="with-pick">
                      {input}
                      <select
                        className="stack-pick"
                        title={t('stacks.title')}
                        aria-label={`${t('stacks.title')}: ${t(field.label)}`}
                        value=""
                        onChange={(event) => {
                          const preset = stacks.find((stack) => stack.id === event.target.value);
                          if (preset) {
                            onText(mergeList(text, preset.tech));
                          }
                        }}
                      >
                        <option value="">{t('stacks.pick')}</option>
                        {stacks.map((stack) => (
                          <option key={stack.id} value={stack.id}>
                            {stack.name}
                          </option>
                        ))}
                      </select>
                    </div>
                  );
                }

                return (
                  <div className={`field${field.full ? ' full' : ''}`} key={field.key}>
                    <label htmlFor={id}>{t(field.label)}</label>
                    {input}
                  </div>
                );
              })}
            </div>
          </div>
        );
      })}
      <button
        type="button"
        className="btn small"
        onClick={() => {
          focusLast.current = true;
          addItem(def.key);
        }}
      >
        + {t(`list.${def.key}.add`)}
      </button>
    </FoldCard>
  );
}
