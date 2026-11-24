import { createApiClient, type ProblemDetails } from '@jmac/api-client';
import { config } from '../shared/config';
import { resolveApiUrl } from '../shared/settings';
import { getToken, invalidateToken } from './auth';

async function rewriteLocalOrigin(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
  if (config.auth !== 'local') {
    return globalThis.fetch(input, init);
  }

  const targetOrigin = await resolveApiUrl();
  if (input instanceof Request) {
    const url = new URL(input.url);
    if (url.origin === targetOrigin) {
      return globalThis.fetch(input, init);
    }

    const nextUrl = `${targetOrigin}${url.pathname}${url.search}`;
    const hasBody = input.method !== 'GET' && input.method !== 'HEAD';
    const body = hasBody ? await input.arrayBuffer() : undefined;
    return globalThis.fetch(nextUrl, {
      method: input.method,
      headers: input.headers,
      ...(body !== undefined ? { body } : {}),
      signal: input.signal,
      ...init,
    });
  }

  const url = new URL(typeof input === 'string' ? input : input.href);
  return globalThis.fetch(`${targetOrigin}${url.pathname}${url.search}`, init);
}

/** The API client of the service worker (the only part of the extension that calls the API). */
export const api = createApiClient({
  baseUrl: config.apiUrl,
  getToken,
  // Resolved on every call, so tests (and fetch wrappers) installed later and dynamic local ports are used.
  fetch: (input, init) => rewriteLocalOrigin(input, init),
});

interface Result {
  response: Response;
}

/**
 * Runs an API call with the current token. When the API rejects the token, the token is renewed once
 * (Entra) and the call repeated; 'signedOut' when there is no valid session. Network errors are thrown.
 */
export async function withSession<T extends Result>(
  call: () => Promise<T>,
): Promise<T | 'signedOut'> {
  if (!(await getToken())) {
    return 'signedOut';
  }

  const first = await call();
  if (first.response.status !== 401) {
    return first;
  }

  await invalidateToken();
  if (!(await getToken())) {
    return 'signedOut';
  }

  const second = await call();
  if (second.response.status === 401) {
    await invalidateToken();
    return 'signedOut';
  }

  return second;
}

export const toProblem = (error: unknown): ProblemDetails =>
  typeof error === 'object' && error !== null ? error : {};
