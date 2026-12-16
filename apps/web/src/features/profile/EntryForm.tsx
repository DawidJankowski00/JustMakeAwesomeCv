import { useEffect, useId, useRef, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useAiError } from '../../shared/aiErrors';
import { ELEMENT_KINDS, type ProjectElementKind } from './api';
import { useLeaveGuard } from './leaveGuard';
import {
  applyProposal,
  missingTexts,
  notProposed,
  targetOf,
  translateError,
  useTranslate,
  type MissingText,
} from './translation';
import { useFold } from '../../shared/ui/folds';
import { MoreDetails } from '../../shared/ui/MoreDetails';
import { buttonClass, inputClass, primaryClass } from '../../shared/ui/styles';
import {
  emptyItem,
  ITEM_MAX,
  LANGUAGE_LEVELS,
  validateEntry,
  type EntryErrors,
  type FormSpec,
  type EntryValues,
  type FieldSpec,
  type ItemValues,
} from './values';

interface EntryFormProps {
  spec: FormSpec;
  initial: EntryValues;
  /** Accessible name of the form ("New experience", "Edit: Developer — Acme"). */
  title: string;
  busy: boolean;
  /** API error shown next to the buttons. */
  error: string | null;
  onSubmit: (value: EntryValues) => void;
  onCancel: () => void;
}

const move = <T,>(list: T[], from: number, to: number) => {
  const next = [...list];
  const [item] = next.splice(from, 1);
  if (item !== undefined) {
    next.splice(to, 0, item);
  }

  return next;
};

/** Add / edit form of one library entry; the fields come from the entry's spec. */
export function EntryForm({
  spec,
  initial,
  title,
  busy,
  error,
  onSubmit,
  onCancel,
}: EntryFormProps) {
  const { t } = useTranslation();
  const prefix = useId();
  const [start] = useState(initial);
  const [value, setValue] = useState(start);
  const mayLeave = useLeaveGuard(JSON.stringify(value) !== JSON.stringify(start));
  const [errors, setErrors] = useState<EntryErrors>({});
  // Remembered for all the forms of My skills together.
  const [moreChosen, chooseMore] = useFold('profile', 'more-details');
  const id = (name: string) => `${prefix}-${name}`;
  const translate = useTranslate();
  const aiError = useAiError();
  /** What happened to each proposal, by the field it is for (a field name or `items.<n>.pl|en`). */
  const [proposals, setProposals] = useState<Record<string, string>>({});
  const [translateStatus, setTranslateStatus] = useState<string | null>(null);
  const missing = missingTexts(value);

  const propose = (texts: MissingText[]) => {
    setTranslateStatus(t('profile.translate.asking'));
    translate.mutate(texts, {
      onSuccess: (results) => {
        const notes: Record<string, string> = {};
        for (const result of results) {
          const target = targetOf(value, result.key);
          if (target) {
            notes[target] =
              result.text === null ? notProposed(t, result) : t('profile.translate.proposed');
          }
        }

        setValue((current) =>
          results.reduce(
            (next, result) =>
              result.text === null ? next : applyProposal(next, result.key, result.text),
            current,
          ),
        );
        setProposals((current) => ({ ...current, ...notes }));
        const filled = results.filter((result) => result.text !== null).length;
        setTranslateStatus(t('profile.translate.done', { filled, total: results.length }));
      },
      onError: (failure) => {
        setTranslateStatus(translateError(aiError, t, failure));
      },
    });
  };

  /** What happened to the proposal for a field, under it. */
  const proposalNote = (target: string) =>
    proposals[target] ? <p className="mt-1 text-sm text-slate-600">{proposals[target]}</p> : null;

  // The opened form takes the focus; a folded field with an error is shown first and focused after that.
  const focusNext = useRef<string | null>(id(spec.fields[0]?.name ?? ''));
  useEffect(() => {
    if (focusNext.current) {
      document.getElementById(focusNext.current)?.focus();
      focusNext.current = null;
    }
  });

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    const found = validateEntry(spec, value, t);
    setErrors(found);
    if (Object.keys(found).length === 0) {
      onSubmit(value);
    } else {
      // Move to the first invalid field, so keyboard and screen reader users find it.
      // Keys are element IDs too: a field, `items.<n>.pl|en`, or `items` (the fieldset).
      focusNext.current = id(Object.keys(found)[0] ?? '');
    }
  };

  const setField = (name: string, next: string) => {
    setValue((current) => ({ ...current, fields: { ...current.fields, [name]: next } }));
  };

  const setItems = (change: (items: ItemValues[]) => ItemValues[]) => {
    setValue((current) => ({ ...current, items: change(current.items) }));
  };

  const fieldError = (name: string) =>
    errors[name] ? (
      <p id={id(`${name}-error`)} className="mt-1 text-sm text-red-700">
        {errors[name]}
      </p>
    ) : null;

  const described = (name: string) =>
    errors[name] ? { 'aria-invalid': true, 'aria-describedby': id(`${name}-error`) } : {};

  const renderField = (field: FieldSpec) => {
    const current = value.fields[field.name] ?? '';
    const common = {
      id: id(field.name),
      name: field.name,
      className: inputClass,
      ...described(field.name),
    };
    const label = (
      <label htmlFor={id(field.name)} className="text-sm font-medium">
        {t(field.label)}
        {field.required && <span aria-hidden="true"> *</span>}
      </label>
    );

    if (field.type === 'checkbox') {
      return (
        <div key={field.name} className="flex items-center gap-2 sm:col-span-2">
          <input
            id={id(field.name)}
            type="checkbox"
            className="size-4"
            checked={value.flags[field.name] ?? false}
            onChange={(event) => {
              setValue((v) => ({
                ...v,
                flags: { ...v.flags, [field.name]: event.target.checked },
              }));
            }}
          />
          {label}
        </div>
      );
    }

    let control;
    if (field.type === 'textarea') {
      control = (
        <textarea
          {...common}
          rows={4}
          maxLength={field.max}
          value={current}
          onChange={(event) => {
            setField(field.name, event.target.value);
          }}
        />
      );
    } else if (field.type === 'level') {
      // An imported level outside the CVMaker list stays selectable.
      const levels: string[] = [...LANGUAGE_LEVELS];
      control = (
        <select
          {...common}
          value={current}
          onChange={(event) => {
            setField(field.name, event.target.value);
          }}
        >
          <option value="">{t('profile.level.none')}</option>
          {levels.map((level) => (
            <option key={level} value={level}>
              {t(`level.${level}`)}
            </option>
          ))}
          {current && !levels.includes(current) && <option value={current}>{current}</option>}
        </select>
      );
    } else {
      control = (
        <input
          {...common}
          type={field.type === 'url' ? 'url' : field.type === 'date' ? 'date' : 'text'}
          {...(field.type === 'url' ? { inputMode: 'url' as const } : {})}
          required={field.required}
          maxLength={field.max}
          value={current}
          onChange={(event) => {
            setField(field.name, event.target.value);
          }}
        />
      );
    }

    return (
      <div key={field.name} className={field.wide ? 'sm:col-span-2' : undefined}>
        {label}
        {control}
        {fieldError(field.name)}
        {proposalNote(field.name)}
      </div>
    );
  };

  const folded = spec.fields.filter((field) => field.more);
  // A folded field that has to be corrected is always shown.
  const moreOpen = moreChosen === true || folded.some((field) => errors[field.name]);
  const items = spec.items;
  const itemName = (index: number) =>
    t(items?.withKind ? 'profile.element' : 'profile.bullet', { n: index + 1 });

  return (
    <form
      aria-label={title}
      className="grid gap-4 rounded-xl border border-blue-200 bg-white p-4 sm:grid-cols-2"
      onSubmit={submit}
      noValidate
    >
      <h3 className="text-lg font-semibold sm:col-span-2">{title}</h3>
      {spec.fields.filter((field) => !field.more).map(renderField)}
      {folded.length > 0 && (
        <MoreDetails
          filled={
            folded.filter((field) =>
              field.type === 'checkbox'
                ? value.flags[field.name]
                : value.fields[field.name]?.trim(),
            ).length
          }
          open={moreOpen}
          onToggle={() => {
            chooseMore(!moreOpen);
          }}
        >
          {folded.map(renderField)}
        </MoreDetails>
      )}

      {items && (
        <fieldset
          id={id('items')}
          tabIndex={-1}
          className="grid gap-3 sm:col-span-2"
          {...described('items')}
        >
          <legend className="mb-2 text-sm font-medium">{t(items.label)}</legend>
          <p className="text-sm text-slate-600">{t('profile.itemsHint')}</p>
          {value.items.map((item, index) => (
            <div
              key={item.key}
              role="group"
              aria-label={itemName(index)}
              className="grid gap-2 rounded-lg border border-slate-200 p-3 sm:grid-cols-2"
            >
              <div>
                <label htmlFor={id(`items.${String(index)}.pl`)} className="text-sm">
                  {t('profile.itemPl', { name: itemName(index) })}
                </label>
                <textarea
                  id={id(`items.${String(index)}.pl`)}
                  className={inputClass}
                  rows={2}
                  maxLength={ITEM_MAX}
                  value={item.textPl}
                  {...described(`items.${String(index)}.pl`)}
                  onChange={(event) => {
                    const next = event.target.value;
                    setItems((rows) =>
                      rows.map((row, i) => (i === index ? { ...row, textPl: next } : row)),
                    );
                  }}
                />
                {fieldError(`items.${String(index)}.pl`)}
                {proposalNote(`items.${String(index)}.pl`)}
              </div>
              <div>
                <label htmlFor={id(`items.${String(index)}.en`)} className="text-sm">
                  {t('profile.itemEn', { name: itemName(index) })}
                </label>
                <textarea
                  id={id(`items.${String(index)}.en`)}
                  className={inputClass}
                  rows={2}
                  maxLength={ITEM_MAX}
                  value={item.textEn}
                  {...described(`items.${String(index)}.en`)}
                  onChange={(event) => {
                    const next = event.target.value;
                    setItems((rows) =>
                      rows.map((row, i) => (i === index ? { ...row, textEn: next } : row)),
                    );
                  }}
                />
                {fieldError(`items.${String(index)}.en`)}
                {proposalNote(`items.${String(index)}.en`)}
              </div>
              <div className="flex flex-wrap items-center gap-2 sm:col-span-2">
                {items.withKind && (
                  <>
                    <label htmlFor={id(`items.${String(index)}.kind`)} className="text-sm">
                      {t('profile.elementKind', { name: itemName(index) })}
                    </label>
                    <select
                      id={id(`items.${String(index)}.kind`)}
                      className="rounded-md border border-slate-300 bg-white px-2 py-1 text-sm"
                      value={item.kind}
                      onChange={(event) => {
                        const kind = event.target.value as ProjectElementKind;
                        setItems((rows) =>
                          rows.map((row, i) => (i === index ? { ...row, kind } : row)),
                        );
                      }}
                    >
                      {ELEMENT_KINDS.map((kind) => (
                        <option key={kind} value={kind}>
                          {t(`profile.kind.${kind}`)}
                        </option>
                      ))}
                    </select>
                  </>
                )}
                <span className="flex-1" />
                <button
                  type="button"
                  className={buttonClass}
                  disabled={index === 0}
                  aria-label={t('profile.moveUpItem', { name: itemName(index) })}
                  onClick={() => {
                    setItems((rows) => move(rows, index, index - 1));
                  }}
                >
                  ↑
                </button>
                <button
                  type="button"
                  className={buttonClass}
                  disabled={index === value.items.length - 1}
                  aria-label={t('profile.moveDownItem', { name: itemName(index) })}
                  onClick={() => {
                    setItems((rows) => move(rows, index, index + 1));
                  }}
                >
                  ↓
                </button>
                <button
                  type="button"
                  className={buttonClass}
                  aria-label={t('profile.removeItem', { name: itemName(index) })}
                  onClick={() => {
                    setItems((rows) => rows.filter((_, i) => i !== index));
                  }}
                >
                  {t('profile.remove')}
                </button>
              </div>
            </div>
          ))}
          {fieldError('items')}
          <div>
            <button
              type="button"
              className={buttonClass}
              disabled={value.items.length >= items.max}
              onClick={() => {
                setItems((rows) => [...rows, emptyItem()]);
              }}
            >
              {t(items.withKind ? 'profile.addElement' : 'profile.addBullet')}
            </button>
          </div>
        </fieldset>
      )}

      <div className="flex flex-wrap items-center gap-3 sm:col-span-2">
        {missing.length > 0 && (
          <>
            <p className="text-sm text-slate-700">
              {t('profile.translate.hint', { n: missing.length })}
            </p>
            <button
              type="button"
              className={buttonClass}
              disabled={translate.isPending}
              onClick={() => {
                propose(missing);
              }}
            >
              {t('profile.translate.start')}
            </button>
          </>
        )}
        <p role="status" className="text-sm text-slate-700">
          {translateStatus}
        </p>
      </div>

      <div className="flex flex-wrap items-center gap-3 sm:col-span-2">
        <button type="submit" className={primaryClass} disabled={busy}>
          {t('profile.save')}
        </button>
        <button
          type="button"
          className={buttonClass}
          onClick={() => {
            if (mayLeave()) {
              onCancel();
            }
          }}
        >
          {t('profile.cancel')}
        </button>
        {error && (
          <p role="alert" className="text-red-700">
            {error}
          </p>
        )}
      </div>
    </form>
  );
}
