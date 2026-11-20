import { useState } from 'react';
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
import { EntryForm } from './EntryForm';
import type { EntrySpec, EntryValues } from './values';

interface EntrySectionProps<K extends EntryKind> {
  spec: EntrySpec<K>;
  entries: EntryTypes[K]['entry'][];
}

type Editing = { mode: 'new' } | { mode: 'edit'; id: string } | null;

/**
 * One kind of library entries: the list in CV order, with add, edit, delete and reorder. Each entry
 * is saved on its own; IDs of kept bullets and elements stay the same, so tailored CVs still find them.
 */
export function EntrySection<K extends EntryKind>({ spec, entries }: EntrySectionProps<K>) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState<Editing>(null);
  const [message, setMessage] = useState('');
  const save = useSaveEntry(spec.kind);
  const remove = useDeleteEntry(spec.kind);
  const reorder = useReorderEntries(spec.kind, (entry, sortOrder) =>
    spec.toRequest(spec.toValues(entry), sortOrder, entry),
  );
  const generic = spec as unknown as EntrySpec<EntryKind>;
  // As a plain union (not the type parameter), so the translation keys below type-check.
  const kind: EntryKind = spec.kind;

  const submit = (entry: EntryTypes[K]['entry'] | undefined, value: EntryValues) => {
    const sortOrder = entry ? entry.sortOrder : entries.length;
    save.mutate(
      { id: entry?.id ?? null, body: spec.toRequest(value, sortOrder, entry) },
      {
        onSuccess: (saved) => {
          setEditing(null);
          setMessage(t('profile.saved', { name: spec.heading(saved) }));
        },
      },
    );
  };

  const form = (entry?: EntryTypes[K]['entry']) => (
    <EntryForm
      spec={generic}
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
        save.reset();
        setEditing(null);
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

  const busy = reorder.isPending || remove.isPending;

  return (
    <section aria-labelledby={`${kind}-title`} className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id={`${kind}-title`} className="text-xl font-semibold">
          {t(`profile.section.${kind}`)}
        </h2>
        {editing?.mode !== 'new' && (
          <button
            type="button"
            className={primaryClass}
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
                    type="button"
                    className={buttonClass}
                    disabled={busy || index === 0}
                    aria-label={t('profile.moveUp', { name: heading })}
                    onClick={() => {
                      moveTo(index, index - 1);
                    }}
                  >
                    ↑
                  </button>
                  <button
                    type="button"
                    className={buttonClass}
                    disabled={busy || index === entries.length - 1}
                    aria-label={t('profile.moveDown', { name: heading })}
                    onClick={() => {
                      moveTo(index, index + 1);
                    }}
                  >
                    ↓
                  </button>
                  <button
                    type="button"
                    className={buttonClass}
                    aria-label={t('profile.editNamed', { name: heading })}
                    onClick={() => {
                      save.reset();
                      setEditing({ mode: 'edit', id: entry.id });
                    }}
                  >
                    {t('profile.edit')}
                  </button>
                  <button
                    type="button"
                    className={buttonClass}
                    disabled={busy}
                    aria-label={t('profile.deleteNamed', { name: heading })}
                    onClick={() => {
                      if (window.confirm(t('profile.confirmDelete', { name: heading }))) {
                        remove.mutate(entry.id, {
                          onSuccess: () => {
                            setMessage(t('profile.deleted', { name: heading }));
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
                </div>
              </li>
            );
          })}
        </ol>
      )}
    </section>
  );
}
