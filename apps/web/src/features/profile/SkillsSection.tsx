import { useEffect, useId, useRef, useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { useFold } from '../../shared/ui/folds';
import { MoreDetails } from '../../shared/ui/MoreDetails';
import { buttonClass, inputClass, primaryClass } from '../../shared/ui/styles';
import { useChangeSkill, type UserSkill } from './api';
import { useLeaveGuard } from './leaveGuard';
import { groupSkills } from './overview';
import { QuickAddSkill } from './QuickAddSkill';
import { skillToRow, validateSkills, type SkillRow } from './skills';

type TextField = 'years' | 'lastUsedYear' | 'note';

/** The form of one skill: the level and the years, with the rest folded. */
function SkillForm({
  skill,
  busy,
  error,
  onSubmit,
  onRemove,
  onCancel,
}: {
  skill: UserSkill;
  busy: boolean;
  error: string | null;
  onSubmit: (row: SkillRow) => void;
  onRemove: () => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const prefix = useId();
  const [start] = useState(() => skillToRow(skill));
  const [row, setRow] = useState(start);
  const [errors, setErrors] = useState<Partial<Record<TextField, string>>>({});
  // Remembered for all the forms of My skills together.
  const [moreChosen, chooseMore] = useFold('profile', 'more-details');
  // A folded field that has to be corrected is always shown.
  const moreOpen = moreChosen === true || Boolean(errors.lastUsedYear ?? errors.note);
  const mayLeave = useLeaveGuard(JSON.stringify(row) !== JSON.stringify(start));
  const id = (field: string) => `${prefix}-${field}`;
  const { name } = skill.skill;

  // The opened form takes the focus; a folded field with an error is shown first and focused after that.
  const focusNext = useRef<string | null>(id('level'));
  useEffect(() => {
    if (focusNext.current) {
      document.getElementById(focusNext.current)?.focus();
      focusNext.current = null;
    }
  });

  const change = (patch: Partial<SkillRow>) => {
    setRow((current) => ({ ...current, ...patch }));
  };

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    const all = validateSkills([row], t);
    const found: Partial<Record<TextField, string>> = {};
    for (const field of ['years', 'lastUsedYear', 'note'] as const) {
      const text = all[`${row.key}.${field}`];
      if (text) {
        found[field] = text;
        focusNext.current ??= id(field);
      }
    }

    setErrors(found);
    if (Object.keys(found).length === 0) {
      onSubmit(row);
    }
  };

  const textField = (field: TextField, label: string) => {
    const problem = errors[field];
    return (
      <div className={field === 'note' ? 'sm:col-span-2' : undefined}>
        <label htmlFor={id(field)} className="text-sm font-medium">
          {t(label)}
        </label>
        <input
          id={id(field)}
          className={inputClass}
          inputMode={field === 'note' ? 'text' : 'decimal'}
          maxLength={field === 'note' ? 300 : 5}
          value={row[field]}
          {...(problem ? { 'aria-invalid': true, 'aria-describedby': id(`${field}-error`) } : {})}
          onChange={(event) => {
            change({ [field]: event.target.value });
          }}
        />
        {problem && (
          <p id={id(`${field}-error`)} className="mt-1 text-sm text-red-700">
            {problem}
          </p>
        )}
      </div>
    );
  };

  return (
    <form
      aria-label={t('profile.editTitle', { name })}
      className="grid gap-4 rounded-xl border border-blue-200 bg-white p-4 sm:grid-cols-2"
      onSubmit={submit}
      noValidate
    >
      <h4 className="text-lg font-semibold sm:col-span-2">{t('profile.editTitle', { name })}</h4>
      <div>
        <label htmlFor={id('level')} className="text-sm font-medium">
          {t('profile.skills.col.level')}
        </label>
        <select
          id={id('level')}
          className={inputClass}
          value={row.level}
          onChange={(event) => {
            change({ level: event.target.value });
          }}
        >
          <option value="">—</option>
          {[1, 2, 3, 4, 5].map((level) => (
            <option key={level} value={String(level)}>
              {t(`profile.skills.level.${String(level)}`)}
            </option>
          ))}
        </select>
      </div>
      {textField('years', 'profile.skills.col.years')}
      <label className="flex items-center gap-2 text-sm font-medium sm:col-span-2">
        <input
          type="checkbox"
          className="size-4"
          checked={row.isHighlighted}
          onChange={(event) => {
            change({ isHighlighted: event.target.checked });
          }}
        />
        {t('profile.skills.col.highlight')}
      </label>
      <MoreDetails
        filled={[start.lastUsedYear, start.note].filter(Boolean).length}
        open={moreOpen}
        onToggle={() => {
          chooseMore(!moreOpen);
        }}
      >
        {textField('lastUsedYear', 'profile.skills.col.lastUsed')}
        {textField('note', 'profile.skills.col.note')}
      </MoreDetails>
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
        <button type="button" className={buttonClass} disabled={busy} onClick={onRemove}>
          {t('profile.skills.removeFromList')}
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

/**
 * The user's skills as a list; the fields open for one skill at a time, and each change is saved on its
 * own. Every skill links to the catalogue, so CV tailoring can tell which technologies the user really knows.
 */
export function SkillsSection({ skills }: { skills: UserSkill[] }) {
  const { t, i18n } = useTranslation();
  const prefix = useId();
  const [editing, setEditing] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const change = useChangeSkill();
  const addId = `${prefix}-add`;
  const editId = (skillId: string) => `${prefix}-edit-${skillId}`;

  // The focused control disappears with the form or the skill: the next one is focused after the render.
  const focusNext = useRef<string | null>(null);
  useEffect(() => {
    if (focusNext.current) {
      document.getElementById(focusNext.current)?.focus();
      focusNext.current = null;
    }
  });

  const close = (focus: string, said = '') => {
    change.reset();
    setEditing(null);
    setMessage(said);
    focusNext.current = focus;
  };

  const groups = groupSkills(skills);
  const listed = groups.flatMap((group) => group.skills);

  const details = (skill: UserSkill) =>
    [
      skill.level === null ? null : t(`profile.skills.level.${String(skill.level)}`),
      skill.yearsOfExperience === null
        ? null
        : t('profile.overview.years', {
            n: new Intl.NumberFormat(i18n.resolvedLanguage).format(skill.yearsOfExperience),
          }),
      skill.lastUsedYear === null
        ? null
        : t('profile.skills.lastUsedIn', { year: skill.lastUsedYear }),
      skill.skill.isApproved ? null : t('profile.skills.unlisted'),
    ]
      .filter(Boolean)
      .join(' · ');

  const form = (skill: UserSkill) => {
    const { id, name } = skill.skill;
    return (
      <SkillForm
        skill={skill}
        busy={change.isPending}
        error={change.error ? t(errorKey(change.error)) : null}
        onSubmit={(row) => {
          change.mutate(
            { skillId: id, row },
            {
              onSuccess: () => {
                close(editId(id), t('profile.saved', { name }));
              },
            },
          );
        }}
        onRemove={() => {
          if (!window.confirm(t('profile.confirmDelete', { name }))) {
            return;
          }

          const index = listed.findIndex((other) => other.skill.id === id);
          const neighbour = listed[index + 1] ?? listed[index - 1];
          change.mutate(
            { skillId: id, row: null },
            {
              onSuccess: () => {
                close(
                  neighbour ? editId(neighbour.skill.id) : addId,
                  t('profile.deleted', { name }),
                );
              },
            },
          );
        }}
        onCancel={() => {
          close(editId(id));
        }}
      />
    );
  };

  return (
    <section aria-labelledby="skills-title" className="grid gap-4">
      <h2 id="skills-title" className="text-xl font-semibold">
        {t('profile.section.skills')}
      </h2>
      <QuickAddSkill skills={skills} inputId={addId} disabled={editing !== null} />
      <p role="status" className={message ? 'text-sm text-slate-700' : 'sr-only'}>
        {message}
      </p>

      {skills.length === 0 ? (
        <p className="text-slate-600">{t('profile.empty.skills')}</p>
      ) : (
        groups.map((group) => {
          const category = t(`cat.${group.category}`, { defaultValue: group.category });
          return (
            <div key={group.category}>
              <h3 className="text-sm font-semibold text-slate-700">{category}</h3>
              <ul
                aria-label={category}
                className="mt-1.5 divide-y divide-slate-100 rounded-xl border border-slate-200 bg-white"
              >
                {group.skills.map((skill) => (
                  <li key={skill.skill.id} className="px-4 py-2">
                    {editing === skill.skill.id ? (
                      form(skill)
                    ) : (
                      <div className="flex items-center gap-3">
                        <div className="min-w-0 flex-1 break-words">
                          <span className="font-medium">{skill.skill.name}</span>
                          {skill.isHighlighted && (
                            <>
                              <span aria-hidden="true"> ★</span>
                              <span className="sr-only"> {t('profile.overview.highlighted')}</span>
                            </>
                          )}
                          {details(skill) && (
                            <span className="ml-2 text-sm text-slate-600">{details(skill)}</span>
                          )}
                          {skill.note && <p className="text-sm text-slate-600">{skill.note}</p>}
                        </div>
                        <button
                          id={editId(skill.skill.id)}
                          type="button"
                          className={buttonClass}
                          disabled={editing !== null || change.isPending}
                          aria-label={t('profile.editNamed', { name: skill.skill.name })}
                          onClick={() => {
                            setMessage('');
                            setEditing(skill.skill.id);
                          }}
                        >
                          {t('profile.edit')}
                        </button>
                      </div>
                    )}
                  </li>
                ))}
              </ul>
            </div>
          );
        })
      )}
    </section>
  );
}
