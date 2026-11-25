import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useAiError } from '../../shared/aiErrors';
import { errorKey } from '../../shared/api';
import { buttonClass, inputClass, primaryClass } from '../../shared/ui/styles';
import { useSaveEntry, type Project } from './api';
import { EntryForm } from './EntryForm';
import {
  accountOf,
  githubKeys,
  isAccount,
  toProjectDraft,
  useDescribeProject,
  useDraftProject,
  useRepositories,
  type GitHubRepository,
  type ProjectDraft,
  type ProjectProposal,
  type RepositoryTechnology,
} from './github';
import { projectSpec } from './values';

interface Opened {
  repository: GitHubRepository;
  existing: Project | undefined;
  draft: ProjectDraft;
  technologies: RepositoryTechnology[];
  proposal: ProjectProposal | null;
}

/** Where the proposal comes from and what the server left out of it, so the user can check it. */
function ProposalNotes({ opened }: { opened: Opened }) {
  const { t } = useTranslation();
  const { proposal, technologies, draft } = opened;
  return (
    <div className="grid gap-3 rounded-xl border border-indigo-200 bg-indigo-50 p-4 text-sm">
      <p>{t(proposal ? 'github.checkAi' : 'github.checkPlain')}</p>
      {technologies.length > 0 && (
        <p>
          {t('github.technologies', {
            list: technologies
              .map((tech) => `${tech.name} (${t(`github.source.${tech.source}`)})`)
              .join(', '),
          })}
        </p>
      )}
      {proposal && proposal.elements.length > 0 && (
        <div>
          <h4 className="font-semibold">{t('github.evidence')}</h4>
          <ul className="mt-1 list-disc pl-5">
            {proposal.elements.map((element, index) => (
              <li key={index}>
                {element.textEn ?? element.textPl}
                <span className="block text-slate-600">
                  {t(`github.source.${element.source}`)}: “{element.evidence}”
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
      {draft.otherDescription && (
        <div>
          <h4 className="font-semibold">{t('github.otherDescription')}</h4>
          {draft.otherDescription.pl && <p lang="pl">{draft.otherDescription.pl}</p>}
          {draft.otherDescription.en && <p lang="en">{draft.otherDescription.en}</p>}
        </div>
      )}
      {proposal && proposal.warnings.length > 0 && (
        <div>
          <h4 className="font-semibold">{t('github.leftOut')}</h4>
          <ul className="mt-1 list-disc pl-5">
            {proposal.warnings.map((warning, index) => (
              <li key={index}>
                {warning.text}
                <span className="block text-slate-600">
                  {t(`github.warning.${warning.code}`, { defaultValue: warning.code })}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
      {proposal?.readmeTruncated && <p>{t('github.truncatedReadme')}</p>}
    </div>
  );
}

/**
 * Projects from a GitHub account: its public repositories, read only when the user asks, and for a
 * chosen one a project to check, correct and save. Nothing is saved before that.
 */
export function GitHubPanel({ projects, onClose }: { projects: Project[]; onClose: () => void }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const prefix = useId();
  const [typed, setTyped] = useState('');
  const [account, setAccount] = useState<string | null>(null);
  const [showAll, setShowAll] = useState(false);
  const [opened, setOpened] = useState<Opened | null>(null);
  const [message, setMessage] = useState('');
  const repositories = useRepositories(account);
  const describe = useDescribeProject();
  const draft = useDraftProject();
  const save = useSaveEntry('projects');
  const aiError = useAiError();
  const busy = describe.isPending || draft.isPending || save.isPending;

  // The form appears below the list; its heading gets the focus, so nobody has to look for it.
  const formTitle = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (opened) {
      formTitle.current?.focus();
    }
  }, [opened]);

  const open = (
    repository: GitHubRepository,
    technologies: RepositoryTechnology[],
    proposal: ProjectProposal | null,
    current: Project[],
  ) => {
    const existing = current.find((project) => project.id === repository.projectId);
    save.reset();
    setOpened({
      repository,
      existing,
      technologies,
      proposal,
      draft: toProjectDraft(
        repository,
        technologies,
        proposal,
        existing,
        projectSpec.items?.max ?? 0,
      ),
    });
  };

  const list = repositories.data?.repositories ?? [];
  const shown = list.filter((r) => showAll || (!r.isFork && !r.isArchived));

  return (
    <section
      aria-labelledby={`${prefix}-title`}
      className="mb-6 grid gap-4 rounded-xl border border-slate-200 bg-white p-5"
    >
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id={`${prefix}-title`} className="text-xl font-semibold">
          {t('github.title')}
        </h2>
        <button type="button" className={buttonClass} onClick={onClose}>
          {t('github.close')}
        </button>
      </div>
      <p id={`${prefix}-hint`} className="text-sm text-slate-700">
        {t('github.hint')}
      </p>
      <form
        className="flex flex-wrap items-end gap-3"
        onSubmit={(event) => {
          event.preventDefault();
          const name = accountOf(typed);
          setOpened(null);
          if (isAccount(name)) {
            setMessage('');
            setAccount(name);
            if (repositories.isError) {
              void client.resetQueries({ queryKey: githubKeys.repositories(name) });
            }
          } else {
            setAccount(null);
            setMessage(t('error.github_account_invalid'));
          }
        }}
      >
        <div className="min-w-0 flex-1">
          <label htmlFor={`${prefix}-account`} className="text-sm font-medium">
            {t('github.account')}
          </label>
          <input
            id={`${prefix}-account`}
            className={inputClass}
            value={typed}
            maxLength={100}
            autoComplete="off"
            spellCheck={false}
            aria-describedby={`${prefix}-hint`}
            onChange={(event) => {
              setTyped(event.target.value);
            }}
          />
        </div>
        <button
          type="submit"
          className={primaryClass}
          disabled={repositories.isFetching || !typed.trim()}
        >
          {t('github.show')}
        </button>
      </form>
      <p role="status" className={message || busy ? 'text-sm text-slate-800' : 'sr-only'}>
        {describe.isPending ? t('github.describing') : draft.isPending ? t('cvs.loading') : message}
      </p>

      {repositories.isFetching && <p>{t('cvs.loading')}</p>}
      {repositories.isError && !repositories.isFetching && (
        <p role="alert" className="text-red-700">
          {aiError(repositories.error)}
        </p>
      )}
      {repositories.data && !repositories.isFetching && (
        <>
          <div className="flex flex-wrap items-center gap-2">
            <input
              id={`${prefix}-all`}
              type="checkbox"
              className="size-4"
              checked={showAll}
              onChange={(event) => {
                setShowAll(event.target.checked);
              }}
            />
            <label htmlFor={`${prefix}-all`} className="text-sm">
              {t('github.showAll')}
            </label>
          </div>
          {repositories.data.truncated && <p className="text-sm">{t('github.truncated')}</p>}
          {shown.length === 0 ? (
            <p className="text-slate-600">{t('github.empty')}</p>
          ) : (
            <ul aria-label={t('github.repositories')} className="grid gap-2">
              {shown.map((repository) => (
                <li
                  key={repository.name}
                  className="flex flex-wrap items-start gap-3 rounded-lg border border-slate-200 p-3"
                >
                  <div className="min-w-0 flex-1 break-words">
                    <a
                      href={repository.url}
                      target="_blank"
                      rel="noopener noreferrer"
                      className="font-medium text-blue-700 underline"
                    >
                      {repository.name}
                    </a>
                    {repository.projectId && (
                      <span className="ml-2 rounded-full bg-emerald-100 px-2 py-0.5 text-xs text-emerald-900">
                        {t('github.inProfile')}
                      </span>
                    )}
                    {repository.isFork && (
                      <span className="ml-2 text-xs text-slate-600">{t('github.fork')}</span>
                    )}
                    {repository.isArchived && (
                      <span className="ml-2 text-xs text-slate-600">{t('github.archived')}</span>
                    )}
                    {repository.description && <p className="text-sm">{repository.description}</p>}
                    <p className="text-xs text-slate-600">
                      {[
                        repository.language,
                        repository.topics.join(', '),
                        repository.stars > 0 ? t('github.stars', { n: repository.stars }) : null,
                      ]
                        .filter(Boolean)
                        .join(' · ')}
                    </p>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    <button
                      type="button"
                      className={buttonClass}
                      disabled={busy}
                      aria-label={t('github.describeNamed', { name: repository.name })}
                      onClick={() => {
                        setMessage('');
                        setOpened(null);
                        describe.mutate(repository, {
                          onSuccess: ({ proposal, projects: current }) => {
                            open(proposal.repository, proposal.technologies, proposal, current);
                          },
                          onError: (error) => {
                            setMessage(`${aiError(error)} ${t('github.withoutAi')}`);
                          },
                        });
                      }}
                    >
                      {t('github.describe')}
                    </button>
                    <button
                      type="button"
                      className={buttonClass}
                      disabled={busy}
                      aria-label={t('github.plainNamed', { name: repository.name })}
                      onClick={() => {
                        setMessage('');
                        setOpened(null);
                        draft.mutate(repository, {
                          onSuccess: ({ draft: result, projects: current }) => {
                            open(result.repository, result.technologies, null, current);
                          },
                          onError: (error) => {
                            setMessage(aiError(error));
                          },
                        });
                      }}
                    >
                      {t('github.plain')}
                    </button>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </>
      )}

      {opened && (
        <div className="grid gap-3">
          <h3 ref={formTitle} tabIndex={-1} className="text-lg font-semibold">
            {t(opened.existing ? 'github.updateTitle' : 'github.newTitle', {
              name: opened.repository.name,
            })}
          </h3>
          <ProposalNotes opened={opened} />
          <EntryForm
            key={`${opened.repository.name}-${String(opened.proposal !== null)}`}
            spec={projectSpec}
            initial={opened.draft.values}
            title={t('github.form', { name: opened.repository.name })}
            busy={save.isPending}
            error={save.error ? t(errorKey(save.error)) : null}
            onSubmit={(value) => {
              const { existing } = opened;
              save.mutate(
                {
                  id: existing?.id ?? null,
                  body: projectSpec.toRequest(
                    value,
                    existing?.sortOrder ?? projects.length,
                    existing,
                  ),
                },
                {
                  onSuccess: (saved) => {
                    setOpened(null);
                    setMessage(t('profile.saved', { name: saved.name }));
                    // The list names the projects made from it (answered from the API's short cache).
                    void client.invalidateQueries({ queryKey: ['github'] });
                  },
                },
              );
            }}
            onCancel={() => {
              setOpened(null);
            }}
          />
        </div>
      )}
    </section>
  );
}

/** The button of the Projects section that opens the panel. */
export function GitHubImport({ projects }: { projects: Project[] }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  return open ? (
    <GitHubPanel
      projects={projects}
      onClose={() => {
        setOpen(false);
      }}
    />
  ) : (
    <p className="mb-4">
      <button
        type="button"
        className={buttonClass}
        onClick={() => {
          setOpen(true);
        }}
      >
        {t('github.open')}
      </button>
    </p>
  );
}
