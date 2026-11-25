import { toDocument, type CvState } from '@jmac/cv-engine';
import { useQuery } from '@tanstack/react-query';
import { api, newIdempotencyKey, unwrap, unwrapWithETag, type Schemas } from '../../shared/api';

export type AppCv = Schemas['CvSummary'];

/** The CVs of the account (the same cache entry as the list of CVs). */
export function useAppCvs() {
  return useQuery({ queryKey: ['cvs'], queryFn: () => unwrap(api.GET('/api/v1/cvs')) });
}

/** What a new version of a saved CV is based on: refused (412) when the CV changed since. */
export async function readETag(id: string): Promise<string | null> {
  const { etag } = await unwrapWithETag(api.GET('/api/v1/cvs/{id}', { params: { path: { id } } }));
  return etag;
}

export interface SaveTarget {
  /** Null: a new CV. */
  cvId: string | null;
  /** The name of a new CV. */
  name: string;
  main: boolean;
}

/** Saves the CV and says where; a retry with the same key never makes a second copy. */
export async function saveToApp(
  cv: CvState,
  target: SaveTarget,
  etag: string | null,
  idempotencyKey: string,
): Promise<{ id: string; name: string; versionNo: number }> {
  if (target.cvId === null) {
    const created = await unwrap(
      api.POST('/api/v1/cvs', {
        body: { name: target.name, content: toDocument(cv), isMaster: target.main },
        headers: { 'Idempotency-Key': idempotencyKey },
      }),
    );
    return { id: created.id, name: created.name, versionNo: created.versionNo };
  }

  const saved = await unwrap(
    api.PUT('/api/v1/cvs/{id}', {
      params: { path: { id: target.cvId } },
      body: { name: null, content: toDocument(cv), changeNote: null },
      headers: { 'Idempotency-Key': idempotencyKey, ...(etag ? { 'If-Match': etag } : {}) },
    }),
  );
  return { id: saved.id, name: saved.name, versionNo: saved.versionNo };
}

export function makeMain(id: string, language: string) {
  return unwrap(
    api.PUT('/api/v1/cvs/masters/{language}', {
      params: { path: { language } },
      body: { cvId: id },
    }),
  );
}

/** One key per thing to save: the same request again has the same key, a changed one a new key. */
export function createRequestKeys() {
  let last = { request: '', key: '' };
  return (cv: CvState, target: SaveTarget, etag: string | null) => {
    const request = JSON.stringify({ cv, target, etag });
    if (request !== last.request) {
      last = { request, key: newIdempotencyKey() };
    }

    return last.key;
  };
}
