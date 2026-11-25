import { Link } from '@tanstack/react-router';
import { useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { buttonClass, inputClass } from '../../shared/ui/styles';
import { AddSkill } from './AddSkill';
import { useAddSkill, type Profile, type UserSkill } from './api';
import {
  expiryOf,
  groupSkills,
  localDay,
  matches,
  overviewEntries,
  type OverviewEntry,
} from './overview';
import { skillToRow } from './skills';
import { LANGUAGE_LEVELS, type EntryKindName } from './values';

/** Bullets shown under an entry because the filter found them there. */
const MAX_ROWS = 3;

function Card({
  title,
  total,
  shown,
  actions,
  wide = false,
  children,
}: {
  title: string;
  total: number;
  shown: number;
  actions: ReactNode;
  wide?: boolean;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <section
      aria-labelledby={id}
      className={`min-w-0 rounded-xl border border-slate-200 bg-white p-5 ${wide ? 'md:col-span-2' : ''}`}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={id} className="text-xl font-semibold">
          {title}{' '}
          <span className="text-base font-normal text-slate-600">
            {shown === total
              ? t('profile.overview.count', { n: total })
              : t('profile.overview.countOf', { n: shown, total })}
          </span>
        </h2>
        <div className="flex flex-wrap gap-2">{actions}</div>
      </div>
      <div className="mt-3">{children}</div>
    </section>
  );
}

function SkillChip({ skill }: { skill: UserSkill }) {
  const { t, i18n } = useTranslation();
  const years =
    skill.yearsOfExperience === null
      ? null
      : t('profile.overview.years', {
          n: new Intl.NumberFormat(i18n.resolvedLanguage).format(skill.yearsOfExperience),
        });
  const level = skill.level === null ? null : t(`profile.skills.level.${String(skill.level)}`);
  const details = [level, years].filter(Boolean).join(' · ');
  return (
    <li
      className={`max-w-full rounded-lg border px-3 py-1.5 text-sm break-words ${skill.isHighlighted ? 'border-blue-300 bg-blue-50' : 'border-slate-200 bg-slate-50'}`}
    >
      <span className="font-medium">{skill.skill.name}</span>
      {skill.isHighlighted && (
        <>
          <span aria-hidden="true"> ★</span>
          <span className="sr-only"> {t('profile.overview.highlighted')}</span>
        </>
      )}
      {details && <span className="block text-xs text-slate-600">{details}</span>}
    </li>
  );
}

function ExpiryBadge({ expiresAt, today }: { expiresAt: string; today: string }) {
  const { t } = useTranslation();
  const expired = expiryOf({ expiresAt }, today) === 'expired';
  return (
    <span
      className={`ml-2 rounded-full px-2 py-0.5 text-xs ${expired ? 'bg-red-100 text-red-800' : 'bg-emerald-100 text-emerald-900'}`}
    >
      {t(expired ? 'profile.overview.expired' : 'profile.overview.validUntil', {
        date: expiresAt,
      })}
    </span>
  );
}

function EntryCard({
  kind,
  entries,
  total,
  filter,
  today,
  wide = false,
}: {
  kind: EntryKindName;
  entries: OverviewEntry[];
  total: number;
  filter: string;
  today: string;
  wide?: boolean;
}) {
  const { t } = useTranslation();
  return (
    <Card
      title={t(`profile.section.${kind}`)}
      total={total}
      shown={entries.length}
      wide={wide}
      actions={
        <>
          <Link to="/profile" search={{ section: kind, open: 'new' }} className={buttonClass}>
            {t(`profile.add.${kind}`)}
          </Link>
          <Link
            to="/profile"
            search={{ section: kind }}
            className={buttonClass}
            aria-label={t('profile.overview.manageNamed', { name: t(`profile.section.${kind}`) })}
          >
            {t('profile.overview.manage')}
          </Link>
        </>
      }
    >
      {entries.length === 0 ? (
        <p className="text-slate-600">{t(`profile.empty.${kind}`)}</p>
      ) : (
        <ul className="grid gap-2">
          {entries.map((entry) => {
            // The bullet that matched is shown: from the heading alone it would not be clear why.
            const found =
              filter.trim() && !matches(filter, [entry.heading, entry.details])
                ? entry.rows.filter((row) =>
                    filter
                      .trim()
                      .split(/\s+/)
                      .some((word) => matches(word, [row])),
                  )
                : [];
            return (
              <li key={entry.id} className="min-w-0 break-words">
                <Link
                  to="/profile"
                  search={{ section: kind, open: entry.id }}
                  className="font-medium text-blue-700 underline"
                  aria-label={t('profile.editNamed', { name: entry.heading })}
                >
                  {entry.heading}
                </Link>
                {entry.expiresAt && <ExpiryBadge expiresAt={entry.expiresAt} today={today} />}
                {entry.details && <p className="text-sm text-slate-600">{entry.details}</p>}
                {found.length > 0 && (
                  <ul className="list-disc pl-5 text-sm text-slate-700">
                    {found.slice(0, MAX_ROWS).map((row, index) => (
                      <li key={index}>{row}</li>
                    ))}
                  </ul>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

/** Everything the AI may choose from at a glance, with a filter over all of it and a quick way to add. */
export function OverviewSection({
  profile,
  now = new Date(),
}: {
  profile: Profile;
  /** The day certificates are checked against (tests set it). */
  now?: Date;
}) {
  const { t } = useTranslation();
  const prefix = useId();
  const [filter, setFilter] = useState('');
  const [message, setMessage] = useState('');
  const addSkill = useAddSkill();
  const today = localDay(now);

  const levelName = (level: string) =>
    (LANGUAGE_LEVELS as readonly string[]).includes(level) ? t(`level.${level}`) : level;
  const categoryName = (category: string) => t(`cat.${category}`, { defaultValue: category });
  const all = overviewEntries(profile, levelName);
  const skills = profile.skills.filter((skill) =>
    matches(filter, [skill.skill.name, categoryName(skill.skill.category), skill.note]),
  );
  const found = (kind: EntryKindName) =>
    all[kind].filter((entry) =>
      matches(filter, [entry.heading, entry.details, ...entry.rows, t(`profile.section.${kind}`)]),
    );
  const kinds: { kind: EntryKindName; wide?: boolean }[] = [
    { kind: 'certifications', wide: true },
    { kind: 'educations' },
    { kind: 'languages' },
    { kind: 'projects' },
    { kind: 'experiences' },
  ];
  const cards = kinds.map(({ kind, wide = false }) => ({ kind, wide, entries: found(kind) }));
  const filtering = filter.trim() !== '';
  const count = skills.length + cards.reduce((sum, card) => sum + card.entries.length, 0);

  return (
    <div className="grid gap-5">
      <div>
        <label htmlFor={`${prefix}-filter`} className="text-sm font-medium">
          {t('profile.overview.filter')}
        </label>
        <input
          id={`${prefix}-filter`}
          type="search"
          className={inputClass}
          value={filter}
          autoComplete="off"
          onChange={(event) => {
            setFilter(event.target.value);
          }}
        />
        <p role="status" className={filtering ? 'mt-1 text-sm text-slate-700' : 'sr-only'}>
          {filtering &&
            (count === 0
              ? t('profile.overview.nothing')
              : t('profile.overview.found', { n: count }))}
        </p>
      </div>

      <div className="grid gap-5 md:grid-cols-2">
        {/* While filtering, a card without a match is left out. */}
        {(!filtering || skills.length > 0) && (
          <Card
            title={t('profile.section.skills')}
            total={profile.skills.length}
            shown={skills.length}
            wide
            actions={
              <Link
                to="/profile"
                search={{ section: 'skills' }}
                className={buttonClass}
                aria-label={t('profile.overview.manageNamed', {
                  name: t('profile.section.skills'),
                })}
              >
                {t('profile.overview.manage')}
              </Link>
            }
          >
            {!filtering && (
              <>
                <AddSkill
                  rows={profile.skills.map(skillToRow)}
                  inputId={`${prefix}-add`}
                  disabled={addSkill.isPending}
                  onAdd={(row) => {
                    setMessage('');
                    addSkill.mutate(row, {
                      onSuccess: ({ added, name }) => {
                        setMessage(
                          t(added ? 'profile.overview.added' : 'profile.overview.alreadyThere', {
                            name,
                          }),
                        );
                      },
                      onError: (error) => {
                        setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
                      },
                    });
                  }}
                />
                <p role="status" className={message ? 'mt-2 text-sm text-slate-700' : 'sr-only'}>
                  {message}
                </p>
              </>
            )}
            {skills.length === 0 ? (
              <p className="mt-3 text-slate-600">{t('profile.empty.skills')}</p>
            ) : (
              <div className="mt-4 grid gap-4">
                {groupSkills(skills).map((group) => (
                  <div key={group.category}>
                    <h3 className="text-sm font-semibold text-slate-700">
                      {categoryName(group.category)}{' '}
                      <span className="font-normal text-slate-600">
                        {t('profile.overview.count', { n: group.skills.length })}
                      </span>
                    </h3>
                    <ul
                      aria-label={categoryName(group.category)}
                      className="mt-1.5 flex flex-wrap gap-2"
                    >
                      {group.skills.map((skill) => (
                        <SkillChip key={skill.id} skill={skill} />
                      ))}
                    </ul>
                  </div>
                ))}
              </div>
            )}
          </Card>
        )}
        {cards.map(
          ({ kind, wide, entries }) =>
            (!filtering || entries.length > 0) && (
              <EntryCard
                key={kind}
                kind={kind}
                entries={entries}
                total={all[kind].length}
                filter={filter}
                today={today}
                wide={wide}
              />
            ),
        )}
      </div>
    </div>
  );
}
