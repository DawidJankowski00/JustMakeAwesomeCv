import createClient, { type Client, type Middleware } from 'openapi-fetch';
import type { components, paths } from './generated/schema';

export type { components, paths };

/** Request and response bodies of the API by schema name, e.g. `Schemas['CvSummary']`. */
export type Schemas = components['schemas'];

export type ApiClient = Client<paths>;

/** RFC 9457 Problem Details as returned by the API; `code` is the stable, translatable error code. */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

/** A failed API call: HTTP status plus the Problem Details body (empty when the body was not JSON). */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails) {
    super(problem.detail ?? problem.title ?? `Request failed with status ${String(status)}`);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
  }

  /** The API error code (e.g. `cv_not_found`), or `http_<status>` when the API sent none. */
  get code(): string {
    return this.problem.code ?? `http_${String(this.status)}`;
  }
}

export interface ApiClientOptions {
  /** API origin, e.g. `https://api.example.com`; an empty string calls the same origin (dev proxy). */
  baseUrl: string;
  /** Returns the access token, or null when the user is not signed in. */
  getToken: () => Promise<string | null>;
  /** Called when the API rejects the token (expired session, restarted development API). */
  onUnauthorized?: () => void;
  fetch?: typeof globalThis.fetch;
}

export function createApiClient(options: ApiClientOptions): ApiClient {
  const client = createClient<paths>({
    baseUrl: options.baseUrl,
    ...(options.fetch ? { fetch: options.fetch } : {}),
  });

  const auth: Middleware = {
    async onRequest({ request }) {
      const token = await options.getToken();
      if (token) {
        request.headers.set('Authorization', `Bearer ${token}`);
      }

      return request;
    },
    onResponse({ response }) {
      if (response.status === 401) {
        options.onUnauthorized?.();
      }

      return undefined;
    },
  };
  client.use(auth);
  return client;
}

interface FetchResult<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

const toProblem = (error: unknown): ProblemDetails =>
  typeof error === 'object' && error !== null ? error : {};

/** Returns the response body or throws `ApiError`. */
export async function unwrap<T>(call: Promise<FetchResult<T>>): Promise<T> {
  const { data, error, response } = await call;
  if (!response.ok || error !== undefined) {
    throw new ApiError(response.status, toProblem(error));
  }

  return data as T;
}

/** Like `unwrap`, also returning the `ETag` header for a later `If-Match`. */
export async function unwrapWithETag<T>(
  call: Promise<FetchResult<T>>,
): Promise<{ data: T; etag: string | null }> {
  const result = await call;
  const data = await unwrap(Promise.resolve(result));
  return { data, etag: result.response.headers.get('ETag') };
}

/** A new key for the `Idempotency-Key` header (retries of the same write must reuse it). */
export const newIdempotencyKey = (): string => crypto.randomUUID();
