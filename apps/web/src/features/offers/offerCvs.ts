import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import { del } from 'idb-keyval';
import { api, unwrap } from '../../shared/api';
import { cloudDraftKey } from '../../shared/cloudDrafts';
import type { CvSummary, OfferDetails } from './api';

/**
 * The user's CVs (the same cache as the CV list), read again when the page is shown and when the window gets the
 * focus: an assistant may have saved one meanwhile.
 */
export function useFreshCvs() {
  return useQuery({
    queryKey: ['cvs'],
    queryFn: () => unwrap(api.GET('/api/v1/cvs')),
    refetchOnMount: 'always',
    refetchOnWindowFocus: 'always',
  });
}

/** The CVs made for the offer, newest first. */
export const cvsOfOffer = (cvs: readonly CvSummary[], offerId: string) =>
  cvs
    .filter((cv) => cv.sourceOfferId === offerId)
    .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt));

/** The label of a chosen CV is its name and version when it was chosen ("Backend CV v2"). */
const hasLabelOf = (cv: CvSummary, label: string | null) =>
  label !== null && label.replace(/ v\d+$/, '') === cv.name;

/**
 * The saved CV the offer goes with and the version of it. The offer keeps only the ID of the version, so it is looked
 * up in the CVs made for the offer and those with the name of the label; null when it is in none of them.
 */
export function useChosenCv(offer: OfferDetails, cvs: readonly CvSummary[]) {
  const versionId = offer.sentCvVersionId;
  const candidates =
    versionId === null
      ? []
      : cvs.filter((cv) => cv.sourceOfferId === offer.id || hasLabelOf(cv, offer.sentCvLabel));
  const versions = useQueries({
    queries: candidates.map((cv) => ({
      queryKey: ['cvs', cv.id, 'versions'],
      queryFn: () =>
        unwrap(api.GET('/api/v1/cvs/{id}/versions', { params: { path: { id: cv.id } } })),
    })),
  });

  for (const [index, cv] of candidates.entries()) {
    const version = versions[index]?.data?.find((v) => v.id === versionId);
    if (version) {
      return { cv, versionNo: version.versionNo };
    }
  }

  return null;
}

export function useDeleteOfferCv() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await unwrap(api.DELETE('/api/v1/cvs/{id}', { params: { path: { id } } }));
      // Unsaved edits of a deleted CV are of no use any more.
      await del(cloudDraftKey(id)).catch(() => undefined);
    },
    onSettled: () => client.invalidateQueries({ queryKey: ['cvs'] }),
  });
}
