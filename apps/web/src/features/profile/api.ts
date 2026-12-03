import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { api, unwrap, type Schemas } from '../../shared/api';
import { rowsToRequest, skillToRow, type SkillRow } from './skills';

export type Profile = Schemas['ProfileResponse'];
export type UserSkill = Schemas['UserSkillResponse'];
export type CatalogSkill = Schemas['SkillResponse'];
export type UserSkillRequest = Schemas['UserSkillRequest'];
export type Experience = Schemas['ExperienceResponse'];
export type ExperienceRequest = Schemas['ExperienceRequest'];
export type Project = Schemas['ProjectResponse'];
export type ProjectRequest = Schemas['ProjectRequest'];
export type ProjectElementKind = Schemas['ProjectElementKind'];
export type Certification = Schemas['CertificationResponse'];
export type CertificationRequest = Schemas['CertificationRequest'];
export type Education = Schemas['EducationResponse'];
export type EducationRequest = Schemas['EducationRequest'];
export type Language = Schemas['LanguageResponse'];
export type LanguageRequest = Schemas['LanguageRequest'];
export type ImportResult = Schemas['ImportResult'];

export const ELEMENT_KINDS: ProjectElementKind[] = [
  'Feature',
  'Architecture',
  'Quality',
  'Deployment',
  'Result',
];

/** Skill categories of the CVMaker editor, in its order (labels come from the `cat.*` keys). */
export const SKILL_CATEGORIES = [
  'lang',
  'backend',
  'frontend',
  'mobile',
  'data',
  'ml',
  'messaging',
  'testing',
  'devops',
  'tools',
  'other',
] as const;

export const profileKeys = {
  all: ['profile'] as const,
  search: (q: string) => ['skills', 'search', q] as const,
};

export function useProfile() {
  return useQuery({
    queryKey: profileKeys.all,
    queryFn: () => unwrap(api.GET('/api/v1/profile')),
  });
}

/** The library as it is now (also what the desktop app changed meanwhile). */
export const fetchProfile = (client: QueryClient) =>
  client.query({
    queryKey: profileKeys.all,
    queryFn: () => unwrap(api.GET('/api/v1/profile')),
    staleTime: 0,
  });

/** Catalogue suggestions for a skill name (names and aliases, e.g. "k8s" finds Kubernetes). */
export function useSkillSearch(q: string) {
  const query = q.trim();
  return useQuery({
    queryKey: profileKeys.search(query),
    enabled: query.length > 0,
    staleTime: 5 * 60_000,
    queryFn: () =>
      unwrap(api.GET('/api/v1/skills/search', { params: { query: { q: query, limit: 8 } } })),
  });
}

export function useReplaceSkills() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (skills: UserSkillRequest[]) =>
      unwrap(api.PUT('/api/v1/profile/skills', { body: { skills } })),
    onSuccess: (skills) => {
      client.setQueryData<Profile>(profileKeys.all, (profile) =>
        profile ? { ...profile, skills } : profile,
      );
    },
  });
}

/**
 * Adds one skill and saves at once. The API replaces the whole list, so the list is read again first: a
 * skill added meanwhile in the desktop app or another tab is never dropped.
 */
export function useAddSkill() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (row: SkillRow) => {
      const current = (await unwrap(api.GET('/api/v1/profile'))).skills;
      const known = current.find((s) => row.skillId !== null && s.skill.id === row.skillId);
      if (known) {
        return { added: false, name: known.skill.name, skills: current };
      }

      const skills = await unwrap(
        api.PUT('/api/v1/profile/skills', {
          body: { skills: rowsToRequest([...current.map(skillToRow), row]) },
        }),
      );
      // A new name the API resolved to a skill already listed adds nothing.
      return { added: skills.length > current.length, name: row.name, skills };
    },
    onSuccess: ({ skills }) => {
      client.setQueryData<Profile>(profileKeys.all, (profile) =>
        profile ? { ...profile, skills } : profile,
      );
    },
  });
}

/** The entries of the library edited one at a time, each with its own endpoints. */
export type EntryKind = 'experiences' | 'projects' | 'certifications' | 'educations' | 'languages';

export interface EntryTypes {
  experiences: { entry: Experience; request: ExperienceRequest };
  projects: { entry: Project; request: ProjectRequest };
  certifications: { entry: Certification; request: CertificationRequest };
  educations: { entry: Education; request: EducationRequest };
  languages: { entry: Language; request: LanguageRequest };
}

type Entry<K extends EntryKind> = EntryTypes[K]['entry'];
type EntryRequest<K extends EntryKind> = EntryTypes[K]['request'];

interface EntryCalls<K extends EntryKind> {
  create: (body: EntryRequest<K>) => Promise<Entry<K>>;
  update: (id: string, body: EntryRequest<K>) => Promise<Entry<K>>;
  remove: (id: string) => Promise<unknown>;
}

const path = (id: string) => ({ params: { path: { id } } });

const calls: { [K in EntryKind]: EntryCalls<K> } = {
  experiences: {
    create: (body) => unwrap(api.POST('/api/v1/profile/experiences', { body })),
    update: (id, body) =>
      unwrap(api.PUT('/api/v1/profile/experiences/{id}', { ...path(id), body })),
    remove: (id) => unwrap(api.DELETE('/api/v1/profile/experiences/{id}', path(id))),
  },
  projects: {
    create: (body) => unwrap(api.POST('/api/v1/profile/projects', { body })),
    update: (id, body) => unwrap(api.PUT('/api/v1/profile/projects/{id}', { ...path(id), body })),
    remove: (id) => unwrap(api.DELETE('/api/v1/profile/projects/{id}', path(id))),
  },
  certifications: {
    create: (body) => unwrap(api.POST('/api/v1/profile/certifications', { body })),
    update: (id, body) =>
      unwrap(api.PUT('/api/v1/profile/certifications/{id}', { ...path(id), body })),
    remove: (id) => unwrap(api.DELETE('/api/v1/profile/certifications/{id}', path(id))),
  },
  educations: {
    create: (body) => unwrap(api.POST('/api/v1/profile/educations', { body })),
    update: (id, body) => unwrap(api.PUT('/api/v1/profile/educations/{id}', { ...path(id), body })),
    remove: (id) => unwrap(api.DELETE('/api/v1/profile/educations/{id}', path(id))),
  },
  languages: {
    create: (body) => unwrap(api.POST('/api/v1/profile/languages', { body })),
    update: (id, body) => unwrap(api.PUT('/api/v1/profile/languages/{id}', { ...path(id), body })),
    remove: (id) => unwrap(api.DELETE('/api/v1/profile/languages/{id}', path(id))),
  },
};

/** Changes a saved entry (the request holds all of it). */
export const updateEntry = <K extends EntryKind>(kind: K, id: string, body: EntryRequest<K>) =>
  calls[kind].update(id, body);

const sorted = <T extends { sortOrder: number }>(items: T[]) =>
  [...items].sort((a, b) => a.sortOrder - b.sortOrder);

/** Puts a saved entry into the cached library (replacing the old copy), so the list updates at once. */
function putCached<K extends EntryKind>(client: QueryClient, kind: K, saved: Entry<K>) {
  client.setQueryData<Profile>(profileKeys.all, (profile) => {
    if (!profile) {
      return profile;
    }

    const list = profile[kind] as Entry<K>[];
    const next = list.some((entry) => entry.id === saved.id)
      ? list.map((entry) => (entry.id === saved.id ? saved : entry))
      : [...list, saved];
    return { ...profile, [kind]: sorted(next) };
  });
}

export function useSaveEntry<K extends EntryKind>(kind: K) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ id, body }: { id: string | null; body: EntryRequest<K> }) =>
      id ? calls[kind].update(id, body) : calls[kind].create(body),
    onSuccess: (saved) => {
      putCached(client, kind, saved);
    },
  });
}

export function useDeleteEntry(kind: EntryKind) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => calls[kind].remove(id),
    onSuccess: (_result, id) => {
      client.setQueryData<Profile>(profileKeys.all, (profile) =>
        profile
          ? { ...profile, [kind]: (profile[kind] as { id: string }[]).filter((e) => e.id !== id) }
          : profile,
      );
    },
  });
}

/**
 * Saves a new order: every entry whose position changed is sent with its new `sortOrder` (the API
 * has no separate reorder endpoint). The library is reloaded afterwards, also after a failure, so the
 * list always shows what the API holds.
 */
export function useReorderEntries<K extends EntryKind>(
  kind: K,
  toRequest: (entry: Entry<K>, sortOrder: number) => EntryRequest<K>,
) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (ordered: Entry<K>[]) => {
      const changed = ordered
        .map((entry, index) => ({ entry, index }))
        .filter(({ entry, index }) => entry.sortOrder !== index);
      for (const { entry, index } of changed) {
        await calls[kind].update(entry.id, toRequest(entry, index));
      }
    },
    onMutate: async (ordered) => {
      await client.cancelQueries({ queryKey: profileKeys.all });
      client.setQueryData<Profile>(profileKeys.all, (profile) =>
        profile
          ? { ...profile, [kind]: ordered.map((entry, index) => ({ ...entry, sortOrder: index })) }
          : profile,
      );
    },
    onSettled: () => invalidateProfile(client),
  });
}

export function useImportCvMaker() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ document, replace }: { document: Record<string, unknown>; replace: boolean }) =>
      unwrap(
        api.POST('/api/v1/profile/import-cvmaker', {
          params: { query: { replace } },
          body: document,
        }),
      ),
    onSuccess: () => invalidateProfile(client),
  });
}

export function invalidateProfile(client: QueryClient) {
  return client.invalidateQueries({ queryKey: profileKeys.all });
}
