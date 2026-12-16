import { Link } from '@tanstack/react-router';
import { useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { Project } from './api';
import { GitHubPanel } from './GitHubPanel';
import { CvMakerImport } from './ImportSection';
import { PdfImport } from './PdfImport';

/** The places entries can be added from, by the name in the address (`/profile?section=import&open=…`). */
const SOURCES = ['pdf', 'github', 'cvmaker'] as const;
type Source = (typeof SOURCES)[number];

const TITLES = {
  pdf: 'profile.from.pdf',
  github: 'github.open',
  cvmaker: 'profile.section.import',
} as const satisfies Record<Source, string>;

/** Once opened, the content stays (only hidden), so folding it loses nothing that was typed. */
function SourceCard({
  title,
  startsOpen,
  children,
}: {
  title: string;
  startsOpen: boolean;
  children: ReactNode;
}) {
  const [open, setOpen] = useState(startsOpen);
  const [used, setUsed] = useState(startsOpen);
  const contentId = useId();
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-5">
      <h3 className="text-lg font-semibold">
        <button
          type="button"
          className="flex w-full items-center justify-between gap-4 rounded text-left focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-blue-600"
          aria-expanded={open}
          aria-controls={contentId}
          onClick={() => {
            setOpen(!open);
            setUsed(true);
          }}
        >
          <span>{title}</span>
          <span aria-hidden="true">{open ? '▴' : '▾'}</span>
        </button>
      </h3>
      <div id={contentId} hidden={!open} className="pt-4">
        {used && children}
      </div>
    </div>
  );
}

/** The one place to fill My skills from a file or GitHub. */
export function AddFromSection({
  projects,
  pending,
  open,
}: {
  projects: Project[];
  /** Proposals waiting for the user. */
  pending: number;
  /** The source opened at once. */
  open?: string | undefined;
}) {
  const { t } = useTranslation();
  const content: Record<Source, ReactNode> = {
    pdf: <PdfImport />,
    github: <GitHubPanel projects={projects} />,
    cvmaker: <CvMakerImport />,
  };

  return (
    <section aria-labelledby="import-title" className="grid gap-4">
      <h2 id="import-title" className="text-xl font-semibold">
        {t('profile.addFrom')}
      </h2>
      {SOURCES.map((source) => (
        <SourceCard key={source} title={t(TITLES[source])} startsOpen={open === source}>
          {content[source]}
        </SourceCard>
      ))}
      <p>
        <Link
          to="/profile"
          search={{ section: 'proposals' }}
          className="text-blue-700 underline focus-visible:outline-2 focus-visible:outline-blue-600"
        >
          {t('profile.reviewProposals', { n: pending })}
        </Link>
      </p>
    </section>
  );
}
