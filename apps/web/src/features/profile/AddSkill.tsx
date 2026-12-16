import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { buttonClass, inputClass } from '../../shared/ui/styles';
import { searchSkills, SKILL_CATEGORIES, useSkillSearch, type CatalogSkill } from './api';
import { skillToRow, type SkillRow } from './skills';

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

/** Finds a skill in the catalogue by its name or alias while it is typed; an unknown name can be added. */
export function AddSkill({
  rows,
  inputId,
  disabled = false,
  onAdd,
}: {
  /** The skills already listed. */
  rows: SkillRow[];
  inputId: string;
  /** While an added skill is being saved. */
  disabled?: boolean;
  onAdd: (row: SkillRow) => void;
}) {
  const { t } = useTranslation();
  const prefix = useId();
  const client = useQueryClient();
  const [query, setQuery] = useState('');
  const [category, setCategory] = useState<string>('other');
  const debounced = useDebounced(query, 250);
  const search = useSkillSearch(debounced);
  const name = query.trim();
  // The catalogue answer for exactly what is typed: until then a known name could be added as new.
  // A failed search counts as "no matches", so skills can still be added; saving reports any merge.
  const settled =
    debounced.trim() === name && !search.isFetching && (search.isSuccess || search.isError);
  const found = settled ? (search.data ?? []) : [];
  const taken = (skill: CatalogSkill) => rows.some((row) => row.skillId === skill.id);
  const suggestions = found.filter((skill) => !taken(skill));
  // Matches by name or alias that are already listed ("k8s" while Kubernetes is on the list): the API
  // would resolve a new "k8s" to the same skill and keep only one of the two rows.
  const listed = found.filter(taken);
  const exact = found.some((skill) => skill.name.toLowerCase() === name.toLowerCase());
  const canAddNew =
    settled &&
    !exact &&
    listed.length === 0 &&
    !rows.some((row) => row.name.toLowerCase() === name.toLowerCase());

  const add = (row: Omit<SkillRow, 'key'>) => {
    onAdd({ ...row, key: `new-${String(++nextKey)}` });
    setQuery('');
  };

  /**
   * Enter adds the skill with exactly this name, or the only one found ("k8s" finds just Kubernetes).
   * With more of them, or none, the user chooses below.
   */
  const addTyped = async (input: HTMLInputElement) => {
    let matching: CatalogSkill[];
    try {
      matching = await searchSkills(client, name);
    } catch {
      // Without the catalogue nothing can be recognised; the button for a new skill still works.
      return;
    }

    const only = matching.length === 1 ? matching[0] : undefined;
    const skill = matching.find((other) => other.name.toLowerCase() === name.toLowerCase()) ?? only;
    // Something else was typed while the catalogue answered.
    if (skill && !taken(skill) && input.value.trim() === name) {
      add(skillToRow({ skill, isHighlighted: false }));
    }
  };

  return (
    <div className="grid gap-3 rounded-xl border border-slate-200 bg-white p-4">
      <div>
        <div>
          <label htmlFor={inputId} className="text-sm font-medium">
            {t('profile.skills.add')}
          </label>
          <input
            id={inputId}
            className={inputClass}
            value={query}
            maxLength={100}
            autoComplete="off"
            aria-describedby={`${prefix}-hint`}
            onChange={(event) => {
              setQuery(event.target.value);
            }}
            onKeyDown={(event) => {
              // Enter that ends the composition of a character is not a choice.
              if (event.key === 'Enter' && !event.nativeEvent.isComposing) {
                event.preventDefault();
                if (name && !disabled) {
                  void addTyped(event.currentTarget);
                }
              }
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
                    disabled={disabled}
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
          {listed.length > 0 && (
            <p className="text-sm text-slate-700">
              {t('profile.skills.alreadyListed', {
                names: listed.map((skill) => skill.name).join(', '),
              })}
            </p>
          )}
          {canAddNew && (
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
                disabled={disabled}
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
