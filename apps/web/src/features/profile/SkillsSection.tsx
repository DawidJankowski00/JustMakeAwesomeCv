import { useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { buttonClass, inputClass, primaryClass } from '../../shared/ui/styles';
import {
  SKILL_CATEGORIES,
  useReplaceSkills,
  useSkillSearch,
  type CatalogSkill,
  type UserSkill,
} from './api';
import { skillToRow, rowsToRequest, validateSkills, type SkillRow } from './skills';

/** Delays a value, so typing does not send a request per key press. */
function useDebounced<T>(value: T, delayMs: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => {
      setDebounced(value);
    }, delayMs);
    return () => {
      clearTimeout(timer);
    };
  }, [value, delayMs]);
  return debounced;
}

let nextKey = 0;

function AddSkill({ rows, onAdd }: { rows: SkillRow[]; onAdd: (row: SkillRow) => void }) {
  const { t } = useTranslation();
  const prefix = useId();
  const [query, setQuery] = useState('');
  const [category, setCategory] = useState<string>('other');
  const search = useSkillSearch(useDebounced(query, 250));
  const name = query.trim();
  const taken = (skill: CatalogSkill) => rows.some((row) => row.skillId === skill.id);
  const suggestions = (search.data ?? []).filter((skill) => !taken(skill));
  const exact = (search.data ?? []).some(
    (skill) => skill.name.toLowerCase() === name.toLowerCase(),
  );

  const add = (row: Omit<SkillRow, 'key'>) => {
    onAdd({ ...row, key: `new-${String(++nextKey)}` });
    setQuery('');
  };

  return (
    <div className="grid gap-3 rounded-xl border border-slate-200 bg-white p-4">
      <div className="grid gap-3 sm:grid-cols-[1fr_auto]">
        <div>
          <label htmlFor={`${prefix}-q`} className="text-sm font-medium">
            {t('profile.skills.add')}
          </label>
          <input
            id={`${prefix}-q`}
            className={inputClass}
            value={query}
            maxLength={100}
            autoComplete="off"
            aria-describedby={`${prefix}-hint`}
            onChange={(event) => {
              setQuery(event.target.value);
            }}
          />
          <p id={`${prefix}-hint`} className="mt-1 text-sm text-slate-600">
            {t('profile.skills.addHint')}
          </p>
        </div>
      </div>
      {name && (
        <div aria-live="polite" className="grid gap-2">
          {suggestions.length > 0 && (
            <ul aria-label={t('profile.skills.suggestions')} className="flex flex-wrap gap-2">
              {suggestions.map((skill) => (
                <li key={skill.id}>
                  <button
                    type="button"
                    className={buttonClass}
                    onClick={() => {
                      add(skillToRow({ skill, isHighlighted: false }));
                    }}
                  >
                    {t('profile.skills.addNamed', {
                      name: skill.name,
                      category: t(`cat.${skill.category}`),
                    })}
                  </button>
                </li>
              ))}
            </ul>
          )}
          {!exact && !search.isFetching && (
            <div className="flex flex-wrap items-end gap-2">
              <div>
                <label htmlFor={`${prefix}-category`} className="text-sm">
                  {t('profile.skills.category')}
                </label>
                <select
                  id={`${prefix}-category`}
                  className="mt-1 block rounded-md border border-slate-300 bg-white px-2 py-2 text-sm"
                  value={category}
                  onChange={(event) => {
                    setCategory(event.target.value);
                  }}
                >
                  {SKILL_CATEGORIES.map((key) => (
                    <option key={key} value={key}>
                      {t(`cat.${key}`)}
                    </option>
                  ))}
                </select>
              </div>
              <button
                type="button"
                className={buttonClass}
                disabled={rows.some((row) => row.name.toLowerCase() === name.toLowerCase())}
                onClick={() => {
                  add({
                    skillId: null,
                    name,
                    category,
                    isApproved: false,
                    level: '',
                    years: '',
                    lastUsedYear: '',
                    isHighlighted: false,
                    note: '',
                  });
                }}
              >
                {t('profile.skills.addNew', { name })}
              </button>
            </div>
          )}
        </div>
      )}
    </div>
  );
}

/**
 * The user's skills, edited as one list and saved together (the API replaces the whole list). Each
 * skill links to the catalogue, so CV tailoring can tell which technologies the user really knows.
 */
export function SkillsSection({ skills }: { skills: UserSkill[] }) {
  const { t } = useTranslation();
  const prefix = useId();
  // The user's unsaved list; without edits the saved list is shown, so a reload (an import, another
  // tab) appears at once but never replaces what the user is editing.
  const [edits, setEdits] = useState<SkillRow[] | null>(null);
  const rows = edits ?? skills.map(skillToRow);
  const dirty = edits !== null;
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [message, setMessage] = useState('');
  const save = useReplaceSkills();

  const edit = (change: (current: SkillRow[]) => SkillRow[]) => {
    setEdits(change(rows));
  };

  const change = (key: string, patch: Partial<SkillRow>) => {
    edit((current) => current.map((row) => (row.key === key ? { ...row, ...patch } : row)));
  };

  const submit = () => {
    const found = validateSkills(rows, t);
    setErrors(found);
    if (Object.keys(found).length > 0) {
      setMessage(found.count ?? t('profile.skills.invalid'));
      return;
    }

    save.mutate(rowsToRequest(rows), {
      onSuccess: () => {
        // The mutation put the saved list into the cache, which `skills` now holds.
        setEdits(null);
        setMessage(t('profile.skills.saved'));
      },
      onError: (error) => {
        setMessage(t(errorKey(error)));
      },
    });
  };

  const cell = (row: SkillRow, field: 'years' | 'lastUsedYear' | 'note', label: string) => {
    const id = `${prefix}-${row.key}-${field}`;
    const error = errors[`${row.key}.${field}`];
    return (
      <td className="px-2 py-2 align-top">
        <input
          id={id}
          aria-label={t(label, { name: row.name })}
          className="w-full rounded-md border border-slate-300 bg-white px-2 py-1"
          inputMode={field === 'note' ? 'text' : 'decimal'}
          maxLength={field === 'note' ? 300 : 5}
          value={row[field]}
          {...(error ? { 'aria-invalid': true, 'aria-describedby': `${id}-error` } : {})}
          onChange={(event) => {
            change(row.key, { [field]: event.target.value });
          }}
        />
        {error && (
          <p id={`${id}-error`} className="mt-1 text-xs text-red-700">
            {error}
          </p>
        )}
      </td>
    );
  };

  return (
    <section aria-labelledby="skills-title" className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="skills-title" className="text-xl font-semibold">
          {t('profile.section.skills')}
        </h2>
        <div className="flex flex-wrap gap-2">
          {dirty && (
            <button
              type="button"
              className={buttonClass}
              onClick={() => {
                setEdits(null);
                setErrors({});
                setMessage('');
              }}
            >
              {t('profile.skills.discard')}
            </button>
          )}
          <button
            type="button"
            className={primaryClass}
            disabled={!dirty || save.isPending}
            onClick={submit}
          >
            {t('profile.skills.save')}
          </button>
        </div>
      </div>
      <p role="status" className={message ? 'text-sm text-slate-700' : 'sr-only'}>
        {message}
      </p>

      <AddSkill
        rows={rows}
        onAdd={(row) => {
          edit((current) => [...current, row]);
        }}
      />

      {rows.length === 0 ? (
        <p className="text-slate-600">{t('profile.empty.skills')}</p>
      ) : (
        <div className="relative min-w-0 overflow-x-auto rounded-xl border border-slate-200 bg-white">
          <table className="w-full min-w-[760px] text-left text-sm">
            <caption className="sr-only">{t('profile.section.skills')}</caption>
            <thead className="border-b border-slate-200 bg-slate-50">
              <tr>
                <th scope="col" className="px-2 py-2">
                  {t('profile.skills.col.skill')}
                </th>
                <th scope="col" className="px-2 py-2">
                  {t('profile.skills.col.level')}
                </th>
                <th scope="col" className="w-24 px-2 py-2">
                  {t('profile.skills.col.years')}
                </th>
                <th scope="col" className="w-24 px-2 py-2">
                  {t('profile.skills.col.lastUsed')}
                </th>
                <th scope="col" className="px-2 py-2">
                  {t('profile.skills.col.highlight')}
                </th>
                <th scope="col" className="px-2 py-2">
                  {t('profile.skills.col.note')}
                </th>
                <th scope="col" className="px-2 py-2">
                  <span className="sr-only">{t('profile.skills.col.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.key} className="border-b border-slate-100 last:border-0">
                  <th scope="row" className="px-2 py-2 align-top font-medium">
                    {row.name}
                    <span className="block text-xs font-normal text-slate-600">
                      {t(`cat.${row.category}`, { defaultValue: row.category })}
                      {!row.isApproved && ` · ${t('profile.skills.unlisted')}`}
                    </span>
                  </th>
                  <td className="px-2 py-2 align-top">
                    <select
                      aria-label={t('profile.skills.levelOf', { name: row.name })}
                      className="rounded-md border border-slate-300 bg-white px-2 py-1"
                      value={row.level}
                      onChange={(event) => {
                        change(row.key, { level: event.target.value });
                      }}
                    >
                      <option value="">—</option>
                      {[1, 2, 3, 4, 5].map((level) => (
                        <option key={level} value={String(level)}>
                          {t(`profile.skills.level.${String(level)}`)}
                        </option>
                      ))}
                    </select>
                  </td>
                  {cell(row, 'years', 'profile.skills.yearsOf')}
                  {cell(row, 'lastUsedYear', 'profile.skills.lastUsedOf')}
                  <td className="px-2 py-2 align-top">
                    <input
                      type="checkbox"
                      className="size-4"
                      aria-label={t('profile.skills.highlightOf', { name: row.name })}
                      checked={row.isHighlighted}
                      onChange={(event) => {
                        change(row.key, { isHighlighted: event.target.checked });
                      }}
                    />
                  </td>
                  {cell(row, 'note', 'profile.skills.noteOf')}
                  <td className="px-2 py-2 align-top">
                    <button
                      type="button"
                      className={buttonClass}
                      aria-label={t('profile.skills.removeOf', { name: row.name })}
                      onClick={() => {
                        edit((current) => current.filter((r) => r.key !== row.key));
                      }}
                    >
                      {t('profile.remove')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
