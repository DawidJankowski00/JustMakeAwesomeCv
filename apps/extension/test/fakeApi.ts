import type { Schemas } from '@jmac/api-client';
import { parseOfferUrl } from '@jmac/offer-url';
import { http, HttpResponse } from 'msw';
import { config } from '../src/shared/config';
import { server } from './server';

type Offer = Schemas['OfferDetails'];
type Failure = 'network' | number;

export interface RecordedRequest {
  method: string;
  path: string;
  search: URLSearchParams;
  headers: Headers;
  body: unknown;
}

/**
 * An in-memory API with the endpoints the service worker uses: development sign-in, duplicate check and
 * offer creation (with idempotency keys and duplicate detection, like the real API).
 */
export function useFakeApi() {
  const state = {
    offers: [] as Offer[],
    requests: [] as RecordedRequest[],
    tokens: new Set<string>(),
    /** Responses forced on the next offer creations, in order. */
    failures: [] as Failure[],
    /** The response and request body stored per idempotency key. */
    replays: new Map<string, { offer: Offer; body: string }>(),
    /** When set, offer creation waits for it before answering (to interleave other calls). */
    hold: null as Promise<void> | null,
    /** The user of each token (`token -> e-mail`), to check who created an offer. */
    owners: new Map<string, string>(),
    createdBy: [] as string[],
  };

  const record = async (request: Request) => {
    const url = new URL(request.url);
    const body: unknown = request.method === 'GET' ? undefined : await request.clone().json();
    state.requests.push({
      method: request.method,
      path: url.pathname,
      search: url.searchParams,
      headers: request.headers,
      body,
    });
  };

  const authorized = (request: Request) =>
    state.tokens.has(request.headers.get('Authorization')?.replace(/^Bearer /, '') ?? '');

  const unauthorized = () => HttpResponse.json({ code: 'unauthorized' }, { status: 401 });
  const summary = (offer: Offer): Schemas['OfferSummary'] => ({
    id: offer.id,
    title: offer.title,
    company: offer.company,
    location: offer.location,
    workMode: offer.workMode,
    source: offer.source,
    sourceUrl: offer.sourceUrl,
    stage: offer.stage,
    appliedAt: offer.appliedAt,
    salaryMin: offer.salaryMin,
    salaryMax: offer.salaryMax,
    salaryCurrency: offer.salaryCurrency,
    salaryPeriod: offer.salaryPeriod,
    rating: offer.rating,
    cvLanguage: offer.cvLanguage,
    createdAt: offer.createdAt,
    updatedAt: offer.updatedAt,
  });

  server.use(
    http.post(`${config.apiUrl}/api/v1/dev/token`, async ({ request }) => {
      const { email } = (await request.json()) as { email: string };
      const token = `token-${email}-${String(state.tokens.size)}`;
      state.tokens.add(token);
      state.owners.set(token, email);
      return HttpResponse.json({
        accessToken: token,
        expiresAt: new Date(Date.now() + 8 * 3600_000).toISOString(),
      });
    }),

    http.get(`${config.apiUrl}/api/v1/offers/duplicates`, async ({ request }) => {
      await record(request);
      if (!authorized(request)) {
        return unauthorized();
      }

      const url = new URL(request.url).searchParams.get('url');
      const exact = state.offers.find((offer) => offer.normalizedUrl === url);
      return HttpResponse.json({ exact: exact ? summary(exact) : null, similar: [] });
    }),

    http.post(`${config.apiUrl}/api/v1/offers`, async ({ request }) => {
      await record(request);
      if (!authorized(request)) {
        return unauthorized();
      }

      if (state.hold) {
        await state.hold;
      }

      const failure = state.failures.shift();
      if (failure === 'network') {
        return HttpResponse.error();
      }

      if (typeof failure === 'number') {
        return HttpResponse.json({ code: `http_${String(failure)}` }, { status: failure });
      }

      const key = request.headers.get('Idempotency-Key') ?? '';
      const text = await request.text();
      const replay = state.replays.get(key);
      if (replay) {
        // The API replays the first response; the same key with another body is an error.
        return replay.body === text
          ? HttpResponse.json(replay.offer, { status: 201 })
          : HttpResponse.json({ code: 'idempotency_key_reused' }, { status: 422 });
      }

      const body = JSON.parse(text) as Schemas['CreateOfferRequest'];
      if (!body.title.trim()) {
        return HttpResponse.json(
          { code: 'validation_failed', errors: { Title: ["'Title' must not be empty."] } },
          { status: 400 },
        );
      }

      const parsed = parseOfferUrl(body.url);
      const existing = state.offers.find((offer) => offer.normalizedUrl === parsed?.normalized);
      if (existing) {
        return HttpResponse.json(
          { code: 'offer_duplicate', existingOfferId: existing.id, stage: existing.stage },
          { status: 409 },
        );
      }

      const now = new Date().toISOString();
      const offer: Offer = {
        id: crypto.randomUUID(),
        source: parsed?.source ?? 'Manual',
        sourceUrl: body.url,
        normalizedUrl: parsed?.normalized ?? null,
        sourceExternalId: parsed?.externalId ?? null,
        applyUrl: body.applyUrl ?? null,
        title: body.title,
        company: body.company,
        location: body.location ?? null,
        workMode: body.workMode ?? 'Unknown',
        contractTypes: null,
        seniority: null,
        salaryMin: body.salaryMin ?? null,
        salaryMax: body.salaryMax ?? null,
        salaryCurrency: body.salaryCurrency ?? null,
        salaryPeriod: body.salaryPeriod ?? null,
        salaryIsGross: body.salaryIsGross ?? null,
        descriptionText: body.descriptionText ?? null,
        descriptionMarkdown: null,
        stage: body.stage ?? 'Applied',
        appliedAt: body.stage === 'Applied' ? now : null,
        cvLanguage: body.cvLanguage ?? null,
        sentCvVersionId: null,
        sentCvLabel: null,
        expiresAt: null,
        notes: body.notes ?? null,
        rating: null,
        createdAt: now,
        updatedAt: now,
        folders: [],
      };
      state.offers.push(offer);
      state.replays.set(key, { offer, body: text });
      const token = request.headers.get('Authorization')?.replace(/^Bearer /, '') ?? '';
      state.createdBy.push(state.owners.get(token) ?? '');
      return HttpResponse.json(offer, { status: 201 });
    }),
  );

  return {
    state,
    requests: (method: string, path: string) =>
      state.requests.filter((request) => request.method === method && request.path === path),
    /** Ends every session, as a restarted development API does. */
    revokeTokens: () => {
      state.tokens.clear();
    },
  };
}
