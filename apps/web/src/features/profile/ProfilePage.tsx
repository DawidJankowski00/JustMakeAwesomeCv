import { Link, useNavigate, useSearch } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { buttonClass } from '../../shared/ui/styles';
import { useProfile } from './api';
import { EntrySection } from './EntrySection';
import { GitHubImport } from './GitHubPanel';
import { ImportSection } from './ImportSection';
import { MissingLanguages } from './MissingLanguages';
import { OverviewSection } from './OverviewSection';
import { useProposalsInbox } from './proposalsApi';
import { ProposalsSection } from './ProposalsSection';
import { isProfileSection, PROFILE_SECTIONS, type ProfileSection } from './sections';
import { SkillsSection } from './SkillsSection';
import {
  certificationSpec,
  educationSpec,
  experienceSpec,
  languageSpec,
  projectSpec,
} from './values';

/**
 * My skills: the profile library, the facts about the user that CVs are built from. AI tailoring only
 * picks from these entries, so what is here is all a tailored CV can say.
 */
export function ProfilePage({
  section,
  open,
}: {
  section: ProfileSection;
  /** An entry's form to open: 'new' or its ID. */
  open?: string | undefined;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const profile = useProfile();
  const proposalsInbox = useProposalsInbox();
  const pendingProposalsCount = proposalsInbox.data?.pending.length ?? 0;
  const tab = (active: boolean) =>
    `rounded-md px-3 py-1.5 text-sm font-medium ${active ? 'bg-slate-900 text-white' : 'text-slate-700 hover:bg-slate-100'}`;

  let content;
  if (section === 'import') {
    content = <ImportSection />;
  } else if (section === 'proposals') {
    content = <ProposalsSection />;
  } else if (profile.isPending) {
    content = <p>{t('cvs.loading')}</p>;
  } else if (profile.isError) {
    content = (
      <div role="alert" className="flex flex-wrap items-center gap-3">
        <p className="text-red-700">{t(errorKey(profile.error))}</p>
        <button
          type="button"
          className={buttonClass}
          onClick={() => {
            void profile.refetch();
          }}
        >
          {t('cvs.retry')}
        </button>
      </div>
    );
  } else {
    const data = profile.data;
    // A closed form leaves the address too, so a reload does not open it again.
    const form = {
      open,
      onClosed: () => {
        if (open) {
          void navigate({ to: '/profile', search: { section }, replace: true });
        }
      },
    };
    content = {
      overview: (
        <>
          <OverviewSection profile={data} />
          <MissingLanguages profile={data} />
        </>
      ),
      skills: <SkillsSection skills={data.skills} />,
      experiences: <EntrySection spec={experienceSpec} entries={data.experiences} {...form} />,
      projects: (
        <>
          <GitHubImport projects={data.projects} />
          <EntrySection spec={projectSpec} entries={data.projects} {...form} />
        </>
      ),
      certifications: (
        <EntrySection spec={certificationSpec} entries={data.certifications} {...form} />
      ),
      educations: <EntrySection spec={educationSpec} entries={data.educations} {...form} />,
      languages: <EntrySection spec={languageSpec} entries={data.languages} {...form} />,
    }[section];
  }

  return (
    <div>
      <h1 className="text-3xl font-bold">{t('profile.title')}</h1>
      <p className="mt-2 max-w-3xl text-slate-700">{t('profile.intro')}</p>
      <nav
        aria-label={t('profile.sections')}
        className="mt-6 mb-6 flex flex-wrap gap-1 rounded-lg border border-slate-200 bg-white p-1"
      >
        {PROFILE_SECTIONS.map((key) => (
          <Link
            key={key}
            to="/profile"
            search={{ section: key }}
            className={tab(section === key)}
            aria-current={section === key ? 'page' : undefined}
          >
            {key === 'proposals' && pendingProposalsCount > 0
              ? `${t(`profile.section.${key}`)} (${String(pendingProposalsCount)})`
              : t(`profile.section.${key}`)}
          </Link>
        ))}
      </nav>
      {content}
    </div>
  );
}

export function ProfileRoute() {
  const search: { section?: unknown; open?: unknown } = useSearch({ strict: false });
  const section = isProfileSection(search.section) ? search.section : 'overview';
  // A new key per section resets the forms when the user switches sections.
  return (
    <ProfilePage
      key={section}
      section={section}
      open={typeof search.open === 'string' ? search.open : undefined}
    />
  );
}
