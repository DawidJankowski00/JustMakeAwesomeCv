import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { del } from 'idb-keyval';
import { api, newIdempotencyKey, unwrap, unwrapWithETag, type Schemas } from '../../shared/api';
import { cloudDraftKey } from '../../shared/cloudDrafts';
import type { AppCv } from './appCvs';

export type OfferChoice = Schemas['OfferSummary'];
/** An offer and the CV version it goes with. */
export type CvUse = Schemas['OfferCvUse'];

export const offerName = (offer: { title: string; company: string }) =>
  `${offer.title} — ${offer.company}`;

/** The CVs made from the profile by AI, newest first; read again every time the list is shown. */
export function useGeneratedCvs() {
  return useQuery({
    queryKey: ['cvs'],
    queryFn: () => unwrap(api.GET('/api/v1/cvs')),
    refetchOnMount: 'always',
    refetchOnWindowFocus: 'always',
    select: (cvs) =>
      cvs
        .filter((cv) => cv.generatedByAi)
        .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt)),
  });
}

/** Every saved offer, the last changed first (the same cache entry as the board of offers). */
export function useSavedOffers() {
  return useQuery({
    queryKey: ['offers', 'board'],
    queryFn: async () => {
      const items: OfferChoice[] = [];
      let cursor: string | undefined;
      do {
        const page = await unwrap(
          api.GET('/api/v1/offers', {
            params: { query: { limit: 200, ...(cursor ? { cursor } : {}) } },
          }),
        );
        items.push(...page.items);
        // A cursor that does not move would loop for ever: stop instead.
        const next = page.nextCursor ?? undefined;
        cursor = next !== cursor ? next : undefined;
      } while (cursor);
      return items;
    },
  });
}

const readUses = () => unwrap(api.GET('/api/v1/offers/cv-uses'));

export function useCvUses() {
  return useQuery({
    queryKey: ['offers', 'cv-uses'],
    queryFn: readUses,
    refetchOnMount: 'always',
  });
}

/** The offers that go with the CV right now: asked for again, so the warning before deleting is true. */
export async function findUses(cvId: string): Promise<CvUse[]> {
  return (await readUses()).filter((use) => use.cvId === cvId);
}

/**
 * Makes the CV, in its current version, the CV of the offer. `mayReplace` is asked when the offer goes with another
 * one; false leaves the offer as it is. A change of the offer made meanwhile is never overwritten (412).
 */
export async function assignToOffer(
  cv: AppCv,
  offerId: string,
  mayReplace: (current: string | null) => boolean,
): Promise<boolean> {
  const params = { path: { id: offerId } };
  const { data: offer, etag } = await unwrapWithETag(api.GET('/api/v1/offers/{id}', { params }));
  if (offer.sentCvVersionId !== null) {
    const same = (await findUses(cv.id)).some(
      (use) => use.offerId === offerId && use.versionNo === cv.currentVersionNo,
    );
    if (!same && !mayReplace(offer.sentCvLabel)) {
      return false;
    }
  }

  await unwrap(
    api.PUT('/api/v1/offers/{id}/cv', {
      params,
      body: { cvId: cv.id, versionNo: cv.currentVersionNo },
      headers: {
        'Idempotency-Key': newIdempotencyKey(),
        ...(etag ? { 'If-Match': etag } : {}),
      },
    }),
  );
  return true;
}

export function useAssignToOffer() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({
      cv,
      offerId,
      mayReplace,
    }: {
      cv: AppCv;
      offerId: string;
      mayReplace: (current: string | null) => boolean;
    }) => assignToOffer(cv, offerId, mayReplace),
    onSettled: () => client.invalidateQueries({ queryKey: ['offers'] }),
  });
}

export function useDeleteGeneratedCv() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await unwrap(api.DELETE('/api/v1/cvs/{id}', { params: { path: { id } } }));
      // Unsaved edits of a deleted CV are of no use any more.
      await del(cloudDraftKey(id)).catch(() => undefined);
    },
    onSettled: () =>
      Promise.all([
        client.invalidateQueries({ queryKey: ['cvs'] }),
        client.invalidateQueries({ queryKey: ['offers', 'cv-uses'] }),
      ]),
  });
}
