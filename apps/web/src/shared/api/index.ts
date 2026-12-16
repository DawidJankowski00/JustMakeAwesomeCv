import { ApiError, createApiClient } from '@jmac/api-client';
import { QueryClient } from '@tanstack/react-query';
import { useAuth } from '../auth';
import { apiUrl } from '../config';
import { checkVersion } from '../version/appVersion';

export { ApiError, newIdempotencyKey, unwrap, unwrapWithETag } from '@jmac/api-client';
export type { Schemas } from '@jmac/api-client';

export const api = createApiClient({
  baseUrl: apiUrl,
  getToken: () => useAuth.getState().getToken(),
  onUnauthorized: () => {
    useAuth.getState().expire();
  },
  // Resolved on every call, so test interceptors installed after this module loads still apply.
  fetch: async (input) => {
    try {
      return await globalThis.fetch(input);
    } catch (error) {
      // No answer at all (a cancelled request is not a TypeError): the app may be restarting for an update.
      if (error instanceof TypeError && new URL(apiUrl).origin === window.location.origin) {
        void checkVersion();
      }

      throw error;
    }
  },
});

/** Client errors (4xx) are final; network errors and 5xx are retried once. */
const shouldRetry = (failureCount: number, error: unknown) =>
  failureCount < 1 && !(error instanceof ApiError && error.status < 500);

export function createQueryClient(options: { retryDelay?: number } = {}): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        retry: shouldRetry,
        refetchOnWindowFocus: false,
        ...(options.retryDelay === undefined ? {} : { retryDelay: options.retryDelay }),
      },
      mutations: { retry: false },
    },
  });
}

export const queryClient = createQueryClient();

/** Translation key of an API error: `error.<code>` when translated, otherwise a generic message. */
export function errorKey(error: unknown): string {
  if (error instanceof ApiError) {
    return `error.${error.code}`;
  }

  return 'error.network';
}
