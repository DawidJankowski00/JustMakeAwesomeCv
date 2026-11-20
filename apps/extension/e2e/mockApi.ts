import { createServer, type IncomingMessage, type Server } from 'node:http';
import { parseOfferUrl } from '@jmac/offer-url';

export const MOCK_API_PORT = 5181;

export interface StoredOffer {
  id: string;
  normalizedUrl: string | null;
  title: string;
  company: string;
  stage: string;
  appliedAt: string | null;
  body: Record<string, unknown>;
}

/**
 * A small stand-in for the API the extension calls in E2E tests: development sign-in, duplicate check
 * and offer creation (idempotency keys and duplicate detection as in the real API).
 */
export class MockApi {
  readonly offers: StoredOffer[] = [];
  readonly requests: {
    method: string;
    path: string;
    query: URLSearchParams;
    headers: IncomingMessage['headers'];
    body: unknown;
  }[] = [];
  /** When set, offer creation answers with this status (e.g. 503: a sleeping server). */
  unavailable: number | null = null;
  private readonly tokens = new Set<string>();
  private readonly replays = new Map<string, StoredOffer>();
  private server: Server | null = null;

  seed(url: string, fields: { title: string; company: string; stage: string; appliedAt?: string }) {
    this.offers.push({
      id: crypto.randomUUID(),
      normalizedUrl: parseOfferUrl(url)?.normalized ?? null,
      appliedAt: fields.appliedAt ?? null,
      body: {},
      ...fields,
    });
  }

  start(): Promise<void> {
    this.server = createServer((request, response) => {
      void this.handle(request).then(({ status, body }) => {
        response.writeHead(status, { 'Content-Type': 'application/json' });
        response.end(body === undefined ? '' : JSON.stringify(body));
      });
    });
    const server = this.server;
    return new Promise((resolve) => server.listen(MOCK_API_PORT, 'localhost', resolve));
  }

  stop(): Promise<void> {
    return new Promise((resolve) => {
      if (this.server) {
        this.server.close(() => {
          resolve();
        });
      } else {
        resolve();
      }
    });
  }

  private summary(offer: StoredOffer) {
    return {
      id: offer.id,
      title: offer.title,
      company: offer.company,
      stage: offer.stage,
      appliedAt: offer.appliedAt,
    };
  }

  private async handle(request: IncomingMessage): Promise<{ status: number; body?: unknown }> {
    const url = new URL(request.url ?? '/', `http://localhost:${String(MOCK_API_PORT)}`);
    const text = await new Promise<string>((resolve) => {
      let data = '';
      request.on('data', (chunk: Buffer) => (data += chunk.toString()));
      request.on('end', () => {
        resolve(data);
      });
    });
    const body: unknown = text ? JSON.parse(text) : undefined;
    this.requests.push({
      method: request.method ?? '',
      path: url.pathname,
      query: url.searchParams,
      headers: request.headers,
      body,
    });

    if (request.method === 'POST' && url.pathname === '/api/v1/dev/token') {
      const token = crypto.randomUUID();
      this.tokens.add(token);
      return {
        status: 200,
        body: { accessToken: token, expiresAt: new Date(Date.now() + 3600_000).toISOString() },
      };
    }

    if (!this.tokens.has(request.headers.authorization?.replace(/^Bearer /, '') ?? '')) {
      return { status: 401, body: { code: 'unauthorized' } };
    }

    if (request.method === 'GET' && url.pathname === '/api/v1/offers/duplicates') {
      const exact = this.offers.find(
        (offer) => offer.normalizedUrl === url.searchParams.get('url'),
      );
      return { status: 200, body: { exact: exact ? this.summary(exact) : null, similar: [] } };
    }

    if (request.method === 'POST' && url.pathname === '/api/v1/offers') {
      if (this.unavailable !== null) {
        return { status: this.unavailable, body: { code: 'unavailable' } };
      }

      const key = String(request.headers['idempotency-key'] ?? '');
      const replay = this.replays.get(key);
      if (replay) {
        return { status: 201, body: this.summary(replay) };
      }

      const fields = body as { url: string | null; title: string; company: string; stage: string };
      const normalizedUrl = parseOfferUrl(fields.url)?.normalized ?? null;
      const existing = this.offers.find((offer) => offer.normalizedUrl === normalizedUrl);
      if (existing) {
        return {
          status: 409,
          body: { code: 'offer_duplicate', existingOfferId: existing.id, stage: existing.stage },
        };
      }

      const offer: StoredOffer = {
        id: crypto.randomUUID(),
        normalizedUrl,
        title: fields.title,
        company: fields.company,
        stage: fields.stage,
        appliedAt: null,
        body: body as Record<string, unknown>,
      };
      this.offers.push(offer);
      this.replays.set(key, offer);
      return { status: 201, body: this.summary(offer) };
    }

    return { status: 404, body: { code: 'not_found' } };
  }
}
