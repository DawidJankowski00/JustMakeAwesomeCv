import {
  useInfiniteQuery,
  useMutation,
  useQuery,
  useQueryClient,
  type InfiniteData,
  type QueryClient,
} from '@tanstack/react-query';
import { api, newIdempotencyKey, unwrap, unwrapWithETag, type Schemas } from '../../shared/api';

export type OfferSummary = Schemas['OfferSummary'];
export type OfferDetails = Schemas['OfferDetails'];
export type StageId = Schemas['StageId'];
export type Stage = Schemas['StageResponse'];
export type WorkMode = Schemas['WorkMode'];
export type OfferSource = Schemas['OfferSource'];
export type SalaryPeriod = NonNullable<Schemas['SalaryPeriod']>;
export type CreateOfferRequest = Schemas['CreateOfferRequest'];
export type UpdateOfferRequest = Schemas['UpdateOfferRequest'];
export type TimelineEntry = Schemas['TimelineEntry'];
export type FileResponse = Schemas['FileResponse'];
export type FolderResponse = Schemas['FolderResponse'];
export type OfferExtraction = Schemas['OfferExtractionResponse'];

type Page = Schemas['PageOfOfferSummary'];

export const WORK_MODES: WorkMode[] = ['Remote', 'Hybrid', 'OnSite', 'Unknown'];
export const SOURCES: OfferSource[] = [
  'JustJoinIt',
  'TheProtocol',
  'Olx',
  'PracaPl',
  'LinkedIn',
  'Manual',
  'Other',
];
export const PERIODS: SalaryPeriod[] = ['Month', 'Hour', 'Day', 'Year'];

export interface OfferFilters {
  q?: string;
  /** A stage, "inProgress" (any active recruitment stage) or nothing. */
  stage?: StageId | 'inProgress';
  source?: OfferSource;
  workMode?: WorkMode;
  sort?: 'updated' | 'applied' | 'company' | 'title' | 'stage';
}

export const offerKeys = {
  all: ['offers'] as const,
  list: (filters: OfferFilters) => ['offers', 'list', filters] as const,
  board: ['offers', 'board'] as const,
  detail: (id: string) => ['offers', 'detail', id] as const,
  timeline: (id: string) => ['offers', 'timeline', id] as const,
  reminders: (id: string) => ['offers', 'reminders', id] as const,
  files: (id: string) => ['offers', 'files', id] as const,
  stats: ['stats'] as const,
};

export function useStages() {
  return useQuery({
    queryKey: ['stages'],
    staleTime: Infinity,
    queryFn: () => unwrap(api.GET('/api/v1/stages')),
  });
}

const listQuery = (filters: OfferFilters, cursor: string | undefined, limit?: number) => ({
  ...(filters.q?.trim() ? { q: filters.q.trim() } : {}),
  ...(filters.stage === 'inProgress'
    ? { inProgress: true }
    : filters.stage
      ? { stage: filters.stage }
      : {}),
  ...(filters.source ? { source: filters.source } : {}),
  ...(filters.workMode ? { workMode: filters.workMode } : {}),
  ...(filters.sort ? { sort: filters.sort } : {}),
  ...(cursor ? { cursor } : {}),
  ...(limit ? { limit } : {}),
});

export function useOffers(filters: OfferFilters) {
  return useInfiniteQuery({
    queryKey: offerKeys.list(filters),
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam }) =>
      unwrap(api.GET('/api/v1/offers', { params: { query: listQuery(filters, pageParam) } })),
    getNextPageParam: (page: Page) => page.nextCursor ?? undefined,
  });
}

/** Every offer, for the board (personal volumes: a few pages at most). */
export function useAllOffers() {
  return useQuery({
    queryKey: offerKeys.board,
    queryFn: async () => {
      const items: OfferSummary[] = [];
      let cursor: string | undefined;
      do {
        const page = await unwrap(
          api.GET('/api/v1/offers', { params: { query: listQuery({}, cursor, 200) } }),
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

export function useOffer(id: string) {
  return useQuery({
    queryKey: offerKeys.detail(id),
    queryFn: () => unwrapWithETag(api.GET('/api/v1/offers/{id}', { params: { path: { id } } })),
  });
}

export function useTimeline(id: string) {
  return useQuery({
    queryKey: offerKeys.timeline(id),
    queryFn: () => unwrap(api.GET('/api/v1/offers/{id}/timeline', { params: { path: { id } } })),
  });
}

export function useReminders(id: string) {
  return useQuery({
    queryKey: offerKeys.reminders(id),
    queryFn: () =>
      unwrap(api.GET('/api/v1/offers/{offerId}/reminders', { params: { path: { offerId: id } } })),
  });
}

export function useCompleteReminder(offerId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) =>
      unwrap(
        api.POST('/api/v1/reminders/{id}/done', {
          params: { path: { id } },
          headers: { 'Idempotency-Key': newIdempotencyKey() },
        }),
      ),
    onSuccess: () => client.invalidateQueries({ queryKey: offerKeys.reminders(offerId) }),
  });
}

export function useDuplicates(input: { url: string; company: string; title: string }) {
  const url = input.url.trim();
  const company = input.company.trim();
  const title = input.title.trim();
  return useQuery({
    queryKey: ['offers', 'duplicates', url, company, title],
    enabled: url.length > 0 || (company.length > 0 && title.length > 0),
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/offers/duplicates', {
          params: {
            query: {
              ...(url ? { url } : {}),
              ...(company ? { company } : {}),
              ...(title ? { title } : {}),
            },
          },
        }),
      ),
  });
}

export function useCreateOffer() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ body, key }: { body: CreateOfferRequest; key: string }) =>
      unwrap(api.POST('/api/v1/offers', { body, headers: { 'Idempotency-Key': key } })),
    onSuccess: () => invalidateOffers(client),
  });
}

export type TailoringResponse = Schemas['TailoringResponse'];
export type CvSummary = Schemas['CvSummary'];

/** Proposes a CV tailored to the offer: facts chosen from the profile library, on the base CV. */
export function useTailorCv(offerId: string) {
  return useMutation({
    mutationFn: (body: { baseCvId: string | null; language: 'pl' | 'en' | null }) =>
      unwrap(
        api.POST('/api/v1/ai/offers/{offerId}/tailor-cv', {
          params: { path: { offerId } },
          body,
        }),
      ),
  });
}

export type TailoringDraftSummary = Schemas['TailoringDraftSummary'];

/** The CV drafts Claude prepared for the offer (through the MCP server), newest first. */
export function useTailoringDrafts(offerId: string) {
  return useQuery({
    queryKey: ['offers', offerId, 'tailoring-drafts'],
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/ai/offers/{offerId}/tailor-cv/drafts', {
          params: { path: { offerId } },
        }),
      ),
  });
}

/** A CV draft, assembled on the profile and the base CV as they are now; nothing without an ID. */
export function useTailoringDraft(draftId: string | null) {
  return useQuery({
    queryKey: ['tailoring-drafts', draftId],
    enabled: draftId !== null,
    queryFn: () =>
      unwrap(
        api.GET('/api/v1/ai/tailor-cv/drafts/{draftId}', {
          params: { path: { draftId: draftId ?? '' } },
        }),
      ),
  });
}

/** Removes a draft the user approved (saved as a CV) or discarded. */
export function useDeleteTailoringDraft(offerId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (draftId: string) => {
      await unwrap(
        api.DELETE('/api/v1/ai/tailor-cv/drafts/{draftId}', { params: { path: { draftId } } }),
      );
    },
    onSettled: () =>
      client.invalidateQueries({ queryKey: ['offers', offerId, 'tailoring-drafts'] }),
  });
}

/** The user's CVs, to choose the base CV (the same cache as the CV list). */
export function useCvChoices() {
  return useQuery({ queryKey: ['cvs'], queryFn: () => unwrap(api.GET('/api/v1/cvs')) });
}

/** The current content of a CV (the base of a tailored CV), or nothing without an ID. */
export function useCvContent(id: string | null) {
  return useQuery({
    queryKey: ['cvs', id, 'content'],
    enabled: id !== null,
    queryFn: () => unwrap(api.GET('/api/v1/cvs/{id}', { params: { path: { id: id ?? '' } } })),
  });
}

/** Saves the tailored CV as a new CV of the account, linked to the offer and marked as made by AI. */
export function useSaveTailoredCv() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({
      name,
      content,
      offerId,
      key,
    }: {
      name: string;
      content: unknown;
      offerId: string;
      key: string;
    }) =>
      unwrap(
        api.POST('/api/v1/cvs', {
          body: { name, content, isMaster: false, sourceOfferId: offerId, author: 'Ai' },
          headers: { 'Idempotency-Key': key },
        }),
      ),
    onSuccess: () => client.invalidateQueries({ queryKey: ['cvs'] }),
  });
}

/** Reads the offer fields from its text with AI (the API caches the result per text). */
export function useExtractOffer() {
  return useMutation({
    mutationFn: (body: { text: string; url: string | null }) =>
      unwrap(api.POST('/api/v1/ai/extract-offer', { body })),
  });
}

export function useUpdateOffer(id: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ body, etag }: { body: UpdateOfferRequest; etag: string | null }) =>
      unwrapWithETag(
        api.PUT('/api/v1/offers/{id}', {
          params: { path: { id } },
          body,
          headers: {
            'Idempotency-Key': newIdempotencyKey(),
            ...(etag ? { 'If-Match': etag } : {}),
          },
        }),
      ),
    onSuccess: (result) => {
      client.setQueryData(offerKeys.detail(id), result);
      void invalidateOffers(client, id);
    },
  });
}

export function useDeleteOffer() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) =>
      unwrap(
        api.DELETE('/api/v1/offers/{id}', {
          params: { path: { id } },
          headers: { 'Idempotency-Key': newIdempotencyKey() },
        }),
      ),
    onSuccess: () => invalidateOffers(client),
  });
}

type ListData = InfiniteData<Page, string | undefined>;

interface Detail {
  data: OfferDetails;
  etag: string | null;
}

/** Applies a stage to every cached copy of the offer (lists, board, details). */
function setCachedStage(client: QueryClient, id: string, stage: StageId) {
  client.setQueriesData<ListData>({ queryKey: ['offers', 'list'] }, (data) =>
    data
      ? {
          ...data,
          pages: data.pages.map((page) => ({
            ...page,
            items: page.items.map((offer) => (offer.id === id ? { ...offer, stage } : offer)),
          })),
        }
      : data,
  );
  client.setQueryData<OfferSummary[]>(offerKeys.board, (data) =>
    data?.map((offer) => (offer.id === id ? { ...offer, stage } : offer)),
  );
  client.setQueryData<Detail>(offerKeys.detail(id), (detail) =>
    detail ? { ...detail, data: { ...detail.data, stage } } : detail,
  );
}

/** The stage of the offer as currently cached anywhere. */
function cachedStage(client: QueryClient, id: string): StageId | undefined {
  const fromBoard = client.getQueryData<OfferSummary[]>(offerKeys.board)?.find((o) => o.id === id);
  const fromDetail = client.getQueryData<Detail>(offerKeys.detail(id))?.data;
  const fromLists = client
    .getQueriesData<ListData>({ queryKey: ['offers', 'list'] })
    .flatMap(([, data]) => data?.pages.flatMap((page) => page.items) ?? [])
    .find((o) => o.id === id);
  return (fromBoard ?? fromDetail ?? fromLists)?.stage;
}

const changeStageKey = ['offers', 'changeStage'] as const;

/**
 * Changes the stage at once in every cached list (optimistic). A refused change puts back only that
 * offer's previous stage, so other changes made meanwhile stay; the data is reloaded once the last
 * running change has finished.
 */
export function useChangeStage() {
  const client = useQueryClient();
  return useMutation({
    mutationKey: changeStageKey,
    mutationFn: ({ id, stage, note }: { id: string; stage: StageId; note?: string }) =>
      unwrap(
        api.POST('/api/v1/offers/{id}/stage', {
          params: { path: { id } },
          body: { stage, note: note?.trim() ? note.trim() : null, source: 'Web' },
          headers: { 'Idempotency-Key': newIdempotencyKey() },
        }),
      ),
    onMutate: async ({ id, stage }) => {
      await client.cancelQueries({ queryKey: offerKeys.all });
      const previous = cachedStage(client, id);
      setCachedStage(client, id, stage);
      return { previous };
    },
    onError: (_error, { id }, context) => {
      if (context?.previous) {
        setCachedStage(client, id, context.previous);
      }
    },
    onSettled: () => {
      // This mutation still counts as running here; reload only after the last one. The reload runs in
      // the background, so the result of the change is reported at once.
      if (client.isMutating({ mutationKey: changeStageKey }) <= 1) {
        void client.invalidateQueries({ queryKey: offerKeys.all });
        void client.invalidateQueries({ queryKey: offerKeys.stats });
      }
    },
  });
}

export function invalidateOffers(client: QueryClient, id?: string) {
  return Promise.all([
    client.invalidateQueries({ queryKey: ['offers', 'list'] }),
    // The last changed offers on the home page; not under 'list', whose cached data has pages.
    client.invalidateQueries({ queryKey: ['offers', 'recent'] }),
    client.invalidateQueries({ queryKey: offerKeys.board }),
    client.invalidateQueries({ queryKey: offerKeys.stats }),
    ...(id
      ? [
          client.invalidateQueries({ queryKey: offerKeys.detail(id) }),
          client.invalidateQueries({ queryKey: offerKeys.timeline(id) }),
        ]
      : []),
  ]);
}
