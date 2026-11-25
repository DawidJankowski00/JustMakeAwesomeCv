import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap, type Schemas } from '../../shared/api';
import { fetchProfile, type Project } from './api';
import { newKey, projectSpec, type EntryValues, type ItemValues } from './values';

export type GitHubRepository = Schemas['GitHubRepositoryResponse'];
export type GitHubDraft = Schemas['GitHubProjectDraft'];
export type ProjectProposal = Schemas['ProjectProposal'];
export type ProposedElement = Schemas['ProposedElement'];
export type RepositoryTechnology = Schemas['RepositoryTechnology'];

/** The same rule as the API (and GitHub) for account names. */
export const isAccount = (value: string) =>
  /^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$/.test(value);

/** "https://github.com/ada/…", "@ada" or "ada" → "ada". */
export function accountOf(typed: string): string {
  const value = typed.trim();
  const link = /^(?:https?:\/\/)?(?:www\.)?github\.com\/([^/?#]+)/i.exec(value);
  return (link?.[1] ?? value).replace(/^@/, '');
}

export const githubKeys = {
  repositories: (account: string) => ['github', account.toLowerCase()] as const,
};

/** Read only once the user asked for an account; never again on its own. */
export function useRepositories(account: string | null) {
  return useQuery({
    queryKey: githubKeys.repositories(account ?? ''),
    enabled: account !== null,
    staleTime: 10 * 60_000,
    retry: false,
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/github/{account}/repositories', {
          params: { path: { account: account ?? '' } },
        }),
      ),
  });
}

const path = ({ account, name }: GitHubRepository) => ({ params: { path: { account, name } } });

/** The name, link and technologies, without AI. */
export function useDraftProject() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (repository: GitHubRepository) => {
      const draft = await unwrap(
        api.GET('/api/v1/github/{account}/repositories/{name}', path(repository)),
      );
      // Read now: an update must start from the project as it is, not as it was when the page opened.
      return { draft, projects: (await fetchProfile(client)).projects };
    },
  });
}

export function useDescribeProject() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (repository: GitHubRepository) => {
      const proposal = await unwrap(
        api.POST('/api/v1/ai/github/{account}/repositories/{name}/describe', path(repository)),
      );
      return { proposal, projects: (await fetchProfile(client)).projects };
    },
  });
}

const same = (a: string | null | undefined, b: string | null | undefined) =>
  (a ?? '').trim().toLowerCase() === (b ?? '').trim().toLowerCase();

/** The technologies already written, then the new ones. */
export function mergeTech(current: string, technologies: RepositoryTechnology[]): string {
  const listed = current
    .split(',')
    .map((name) => name.trim())
    .filter(Boolean);
  const added = technologies
    .map((technology) => technology.name)
    .filter((name) => !listed.some((other) => same(other, name)));
  return [...listed, ...added].join(', ').slice(0, 1000);
}

export interface ProjectDraft {
  values: EntryValues;
  /** The proposed description when the project has its own, which stays in the form. */
  otherDescription: { pl: string | null; en: string | null } | null;
}

/**
 * The form of a project from a repository. What the user wrote before is never replaced: an update keeps
 * their name, descriptions and elements (with their IDs) and adds what is new.
 */
export function toProjectDraft(
  repository: GitHubRepository,
  technologies: RepositoryTechnology[],
  proposal: ProjectProposal | null,
  existing: Project | undefined,
  maxElements: number,
): ProjectDraft {
  const values = projectSpec.toValues(existing);
  const field = (name: string) => values.fields[name] ?? '';
  const pl = proposal?.descriptionPl ?? null;
  const en = proposal?.descriptionEn ?? null;
  const keepsOwn =
    (pl !== null && field('descriptionPl') !== '' && !same(field('descriptionPl'), pl)) ||
    (en !== null && field('descriptionEn') !== '' && !same(field('descriptionEn'), en));

  const proposed: ItemValues[] = (proposal?.elements ?? [])
    .filter(
      (element) =>
        !values.items.some(
          (item) =>
            (element.textPl !== null && same(item.textPl, element.textPl)) ||
            (element.textEn !== null && same(item.textEn, element.textEn)),
        ),
    )
    .map((element) => ({
      key: newKey(),
      id: null,
      textPl: element.textPl ?? '',
      textEn: element.textEn ?? '',
      kind: element.kind,
    }));

  return {
    values: {
      fields: {
        ...values.fields,
        name: field('name') || repository.name,
        link: field('link') || repository.url,
        tech: mergeTech(field('tech'), technologies),
        descriptionPl: field('descriptionPl') || (pl ?? ''),
        descriptionEn: field('descriptionEn') || (en ?? ''),
      },
      flags: { isPublic: existing ? (values.flags.isPublic ?? false) : true },
      items: [...values.items, ...proposed].slice(0, Math.max(maxElements, values.items.length)),
    },
    otherDescription: keepsOwn ? { pl, en } : null,
  };
}
