import { emptyState, toDocument, type CvState, type Language } from '@jmac/cv-engine';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { del } from 'idb-keyval';
import { api, newIdempotencyKey, unwrap, type Schemas } from '../../shared/api';
import { cloudDraftKey } from '../../shared/cloudDrafts';

export type CvSummary = Schemas['CvSummary'];
export type CvVersionSummary = Schemas['CvVersionSummary'];
export type CvResponse = Schemas['CvResponse'];

export const cvKeys = {
  all: ['cvs'] as const,
  versions: (id: string) => ['cvs', id, 'versions'] as const,
  version: (id: string, versionNo: number) => ['cvs', id, 'versions', versionNo] as const,
};

export function useCvs() {
  return useQuery({
    queryKey: cvKeys.all,
    queryFn: () => unwrap(api.GET('/api/v1/cvs')),
  });
}

/** Creates a CV in the account. `idempotencyKey` makes retries of the same creation safe. */
export function createCv(name: string, cv: CvState, idempotencyKey = newIdempotencyKey()) {
  return unwrap(
    api.POST('/api/v1/cvs', {
      body: { name, content: toDocument(cv), isMaster: false },
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  );
}

export function useCreateCv() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ name, lang }: { name: string; lang: Language }) =>
      createCv(name, emptyState(lang)),
    onSuccess: () => client.invalidateQueries({ queryKey: cvKeys.all }),
  });
}

export function useDeleteCv() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await unwrap(api.DELETE('/api/v1/cvs/{id}', { params: { path: { id } } }));
      // Unsaved edits of a deleted CV are of no use any more.
      await del(cloudDraftKey(id)).catch(() => undefined);
    },
    onSuccess: () => client.invalidateQueries({ queryKey: cvKeys.all }),
  });
}

export function useSetMaster() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ id, language }: { id: string; language: string }) =>
      unwrap(
        api.PUT('/api/v1/cvs/masters/{language}', {
          params: { path: { language } },
          body: { cvId: id },
        }),
      ),
    onSuccess: () => client.invalidateQueries({ queryKey: cvKeys.all }),
  });
}

export function useCvVersions(id: string) {
  return useQuery({
    queryKey: cvKeys.versions(id),
    queryFn: () => unwrap(api.GET('/api/v1/cvs/{id}/versions', { params: { path: { id } } })),
  });
}

export function useCvVersion(id: string, versionNo: number | null) {
  return useQuery({
    queryKey: cvKeys.version(id, versionNo ?? 0),
    enabled: versionNo !== null,
    // Versions never change: keep them as long as the page is open.
    staleTime: Infinity,
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/cvs/{id}/versions/{versionNo}', {
          params: { path: { id, versionNo: versionNo ?? 0 } },
        }),
      ),
  });
}

export function useRestoreVersion(id: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (versionNo: number) =>
      unwrap(
        api.POST('/api/v1/cvs/{id}/versions/{versionNo}/restore', {
          params: { path: { id, versionNo } },
        }),
      ),
    onSuccess: () => client.invalidateQueries({ queryKey: cvKeys.all }),
  });
}
