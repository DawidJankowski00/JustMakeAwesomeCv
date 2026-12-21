import type { CvState } from '@jmac/cv-engine';
import { useQuery } from '@tanstack/react-query';
import { api, unwrap, type Schemas } from '../../shared/api';
import { toCvState } from '../../shared/guestStorage';

type VersionSummary = Schemas['CvVersionSummary'];

/** A saved change Undo or Redo is about: the CV before and after it, and who made it. */
export interface SavedChange {
  author: VersionSummary['createdBy'];
  before: CvState;
  after: CvState;
}

/** Who made a saved change, in the words of the Changes panel. */
export function savedChangeAuthorKey(author: SavedChange['author']): string {
  switch (author) {
    case 'Ai':
      return 'changes.author.ai';
    case 'Restore':
      return 'changes.author.restore';
    case 'Import':
    case 'User':
      return 'changes.author.user';
  }
}

const position = (version: VersionSummary) => version.standsForVersionNo ?? version.versionNo;

/**
 * The version whose change Undo takes back or Redo makes again, by the rules of the API: a version
 * made by an undo or a redo stands for an earlier one, every other is a change of the one before it.
 */
export function findSavedStep(
  versions: VersionSummary[],
  currentNo: number,
  direction: 'undo' | 'redo',
): VersionSummary | undefined {
  const byNo = new Map(versions.map((version) => [version.versionNo, version]));
  const current = byNo.get(currentNo);
  if (!current) {
    return undefined;
  }

  if (direction === 'undo') {
    return position(current) > 1 ? byNo.get(position(current)) : undefined;
  }

  if (current.standsForVersionNo == null) {
    return undefined;
  }

  return versions
    .filter((change) => {
      const before = byNo.get(change.versionNo - 1);
      return (
        change.standsForVersionNo == null &&
        before !== undefined &&
        position(before) === position(current)
      );
    })
    .sort((a, b) => b.versionNo - a.versionNo)[0];
}

/** Reads the saved change that the next Undo or Redo is about, to say it on the button. */
export function useSavedChange(
  cvId: string,
  versionNo: number,
  direction: 'undo' | 'redo',
  enabled: boolean,
): SavedChange | undefined {
  return (
    useQuery({
      queryKey: ['cv-saved-step', cvId, versionNo, direction],
      enabled,
      staleTime: Infinity,
      queryFn: async (): Promise<SavedChange | null> => {
        const versions = await unwrap(
          api.GET('/api/v1/cvs/{id}/versions', { params: { path: { id: cvId } } }),
        );
        const change = findSavedStep(versions, versionNo, direction);
        if (!change) {
          return null;
        }

        // As the form reads it: how a version was written (a missing empty field) is not a change.
        const content = async (no: number) => {
          const version = await unwrap(
            api.GET('/api/v1/cvs/{id}/versions/{versionNo}', {
              params: { path: { id: cvId, versionNo: no } },
            }),
          );
          return toCvState(version.content);
        };
        const [before, after] = await Promise.all([
          content(change.versionNo - 1),
          content(change.versionNo),
        ]);
        return { author: change.createdBy, before, after };
      },
    }).data ?? undefined
  );
}
