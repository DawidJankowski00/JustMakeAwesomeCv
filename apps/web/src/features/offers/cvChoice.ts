import { useMutation, useMutationState, useQueryClient } from '@tanstack/react-query';
import { api, newIdempotencyKey, unwrap, unwrapWithETag } from '../../shared/api';
import { invalidateOffers, offerKeys, type CvSummary, type OfferDetails } from './api';

/** A saved CV in the version the user saw when choosing it. */
export interface CvChoice {
  cvId: string;
  versionNo: number;
}

/** The CVs made for the offer first, then the main CV in its CV language; the rest as the API lists them. */
export function orderCvChoices(
  cvs: readonly CvSummary[],
  offer: { id?: string; cvLanguage?: string | null },
): CvSummary[] {
  const rank = (cv: CvSummary) => {
    if (offer.id && cv.sourceOfferId === offer.id) {
      return 0;
    }

    return cv.isMaster && cv.language === offer.cvLanguage ? 1 : 2;
  };
  // Array sorting is stable, so CVs of the same rank keep their order.
  return [...cvs].sort((a, b) => rank(a) - rank(b));
}

/** Sets the CV the offer goes with (null: none), unless the offer changed meanwhile. */
export function useSetOfferCv(offerId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ choice, etag }: { choice: CvChoice | null; etag: string | null }) =>
      unwrapWithETag(
        api.PUT('/api/v1/offers/{id}/cv', {
          params: { path: { id: offerId } },
          body: { cvId: choice?.cvId ?? null, versionNo: choice?.versionNo ?? null },
          headers: {
            'Idempotency-Key': newIdempotencyKey(),
            ...(etag ? { 'If-Match': etag } : {}),
          },
        }),
      ),
    onSuccess: (result: { data: OfferDetails; etag: string | null }) => {
      client.setQueryData(offerKeys.detail(offerId), result);
      void invalidateOffers(client, offerId);
    },
  });
}

const addPdfKey = ['offers', 'addCvPdf'] as const;

/** Puts the PDF of the offer's CV into its CV folder. Printing can take a few seconds. */
export function useAddCvPdf() {
  const client = useQueryClient();
  return useMutation({
    mutationKey: addPdfKey,
    mutationFn: (offerId: string) =>
      unwrap(api.POST('/api/v1/offers/{id}/cv/pdf', { params: { path: { id: offerId } } })),
    onSuccess: (_file, offerId) => client.invalidateQueries({ queryKey: offerKeys.files(offerId) }),
  });
}

/** The last PDF asked for on this offer, also when another page (a new offer) asked for it. */
export function useCvPdfState(offerId: string) {
  return useMutationState({
    filters: { mutationKey: addPdfKey, predicate: (m) => m.state.variables === offerId },
    select: (m) => ({ status: m.state.status, error: m.state.error }),
  }).at(-1);
}
