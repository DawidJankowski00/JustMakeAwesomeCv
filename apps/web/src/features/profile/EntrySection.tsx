import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { buttonClass, primaryClass } from '../../shared/ui/styles';
import {
  useDeleteEntry,
  useReorderEntries,
  useSaveEntry,
  type EntryKind,
  type EntryTypes,
} from './api';
import { MoreActions } from './disclosure';
import { EntryForm } from './EntryForm';
import type { EntrySpec, EntryValues } from './values';

interface EntrySectionProps<K extends EntryKind> {
  spec: EntrySpec<K>;
  entries: EntryTypes[K]['entry'][];
  /** Opened at once: the form of a new entry ('new') or of the entry with this ID. */
  open?: string | undefined;
  /** The opened form was closed. */
  onClosed?: (() => void) | undefined;
}

type Editing = { mode: 'new' } | { mode: 'edit'; id: string } | null;

/**
 * One kind of library entries: the list in CV order, with add, edit, delete and reorder. Each entry
 * is saved on its own; IDs of kept bullets and elements stay the same, so tailored CVs still find them.
 */
export function EntrySection<K extends EntryKind>({
  spec,
  entries,
  open,
  onClosed,
}: EntrySectionProps<K>) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState<Editing>(() => {
    if (open === 'new') {
      return { mode: 'new' };
    }

    // An entry that is gone meanwhile opens nothing.
    return entries.some((entry) => entry.id === open) && open ? { mode: 'edit', id: open } : null;
  });
  const [message, setMessage] = useState('');
  const save = useSaveEntry(spec.kind);
  const remove = useDeleteEntry(spec.kind);
  const reorder = useReorderEntries(spec.kind, (entry, sortOrder) =>
    spec.toRequest(spec.toValues(entry), sortOrder, entry),
  );
  // As a plain union (not the type parameter), so the translation keys below type-check.
  const kind: EntryKind = spec.kind;
  const prefix = useId();
  const addId = `${prefix}-add`;
  const editId = (id: string) => `${prefix}-edit-${id}`;

  // When a form closes or an entry is deleted, the focused control disappears; the element to focus
  // instead (the entry's Edit button, a neighbour, or Add) is focused after the next render.
  const focusNext = useRef<string | null>(null);
  useEffect(() => {
    if (focusNext.current) {
      document.getElementById(focusNext.current)?.focus();
      focusNext.current = null;
    }
  });

  const close = (focus: string) => {
    save.reset();
    setEditing(null);
    focusNext.current = focus;
    onClosed?.();
  };

  const submit = (entry: EntryTypes[K]['entry'] | undefined, value: EntryValues) => {
    const sortOrder = entry ? entry.sortOrder : entries.length;
    save.mutate(
      { id: entry?.id ?? null, body: spec.toRequest(value, sortOrder, entry) },
      {
        onSuccess: (saved) => {
          close(editId(saved.id));
          setMessage(t('profile.saved', { name: spec.heading(saved) }));
        },
      },
    );
  };

  const form = (entry?: EntryTypes[K]['entry']) => (
    <EntryForm
      spec={spec}
      initial={spec.toValues(entry)}
      title={
        entry ? t('profile.editTitle', { name: spec.heading(entry) }) : t(`profile.new.${kind}`)
      }
      busy={save.isPending}
      error={save.error ? t(errorKey(save.error)) : null}
      onSubmit={(value) => {
        submit(entry, value);
      }}
      onCancel={() => {
        close(entry ? editId(entry.id) : addId);
      }}
    />
  );

  const moveTo = (from: number, to: number) => {
    const next = [...entries];
    const [entry] = next.splice(from, 1);
    if (entry) {
      next.splice(to, 0, entry);
      reorder.mutate(next, {
        onError: (error) => {
          setMessage(t(errorKey(error)));
        },
      });
    }
  };

  // One change at a time: a reorder sends whole entries built from the cached copies, so it must not
  // run while an entry is being edited or saved (it would write the old values back), and opening
  // another form would drop the unsaved edits of the open one.
  const locked = editing !== null || save.isPending || reorder.isPending || remove.isPending;

  return (
    <section aria-labelledby={`${kind}-title`} className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id={`${kind}-title`} className="text-xl font-semibold">
          {t(`profile.section.${kind}`)}
        </h2>
        {editing?.mode !== 'new' && (
          <button
            id={addId}
            type="button"
            className={primaryClass}
            disabled={locked}
            onClick={() => {
              save.reset();
              setEditing({ mode: 'new' });
            }}
          >
            {t(`profile.add.${kind}`)}
          </button>
        )}
      </div>
      <p role="status" className={message ? 'text-sm text-slate-700' : 'sr-only'}>
        {message}
      </p>

      {editing?.mode === 'new' && form()}

      {entries.length === 0 && editing?.mode !== 'new' ? (
        <p className="text-slate-600">{t(`profile.empty.${kind}`)}</p>
      ) : (
        <ol className="grid gap-3">
          {entries.map((entry, index) => {
            const heading = spec.heading(entry);
            if (editing?.mode === 'edit' && editing.id === entry.id) {
              return <li key={entry.id}>{form(entry)}</li>;
            }

            const details = spec.details(entry);
            const rows =
              'bullets' in entry ? entry.bullets : 'elements' in entry ? entry.elements : [];
            return (
              <li
                key={entry.id}
                className="flex flex-wrap items-start gap-3 rounded-xl border border-slate-200 bg-white p-4"
              >
                <div className="min-w-0 flex-1">
                  <h3 className="font-semibold">{heading}</h3>
                  {details && <p className="text-sm text-slate-600">{details}</p>}
                  {rows.length > 0 && (
                    <p className="mt-1 text-sm text-slate-600">
                      {t(spec.items?.withKind ? 'profile.elementCount' : 'profile.bulletCount', {
                        n: rows.length,
                      })}
                    </p>
                  )}
                </div>
                <div className="flex flex-wrap gap-2">
                  <button
                    id={editId(entry.id)}
                    type="button"
                    className={buttonClass}
                    disabled={locked}
                    aria-label={t('profile.editNamed', { name: heading })}
                    onClick={() => {
                      save.reset();
                      setEditing({ mode: 'edit', id: entry.id });
                    }}
                  >
                    {t('profile.edit')}
                  </button>
                  <MoreActions name={heading}>
                    <button
                      type="button"
                      className={buttonClass}
                      disabled={locked || index === 0}
                      aria-label={t('profile.moveUpNamed', { name: heading })}
                      onClick={() => {
                        moveTo(index, index - 1);
                      }}
                    >
                      {t('profile.moveUp')}
                    </button>
                    <button
                      type="button"
                      className={buttonClass}
                      disabled={locked || index === entries.length - 1}
                      aria-label={t('profile.moveDownNamed', { name: heading })}
                      onClick={() => {
                        moveTo(index, index + 1);
                      }}
                    >
                      {t('profile.moveDown')}
                    </button>
                    <button
                      type="button"
                      className={buttonClass}
                      disabled={locked}
                      aria-label={t('profile.deleteNamed', { name: heading })}
                      onClick={() => {
                        if (window.confirm(t('profile.confirmDelete', { name: heading }))) {
                          remove.mutate(entry.id, {
                            onSuccess: () => {
                              setMessage(t('profile.deleted', { name: heading }));
                              const neighbour = entries[index + 1] ?? entries[index - 1];
                              focusNext.current = neighbour ? editId(neighbour.id) : addId;
                            },
                            onError: (error) => {
                              setMessage(t(errorKey(error)));
                            },
                          });
                        }
                      }}
                    >
                      {t('profile.delete')}
                    </button>
                  </MoreActions>
                </div>
              </li>
            );
          })}
        </ol>
      )}
    </section>
  );
}
