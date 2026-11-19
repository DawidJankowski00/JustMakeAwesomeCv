import { describe, expect, it, vi } from 'vitest';
import { ApiError, createApiClient, unwrap, unwrapWithETag } from '../src/index';

const json = (body: unknown, init: { status?: number; headers?: Record<string, string> } = {}) =>
  new Response(JSON.stringify(body), {
    status: init.status ?? 200,
    headers: { 'Content-Type': 'application/json', ...init.headers },
  });

function clientWith(response: () => Response, token: string | null = 'token-1') {
  const requests: Request[] = [];
  const onUnauthorized = vi.fn();
  const client = createApiClient({
    baseUrl: 'https://api.test',
    getToken: () => Promise.resolve(token),
    onUnauthorized,
    fetch: (input) => {
      requests.push(input as Request);
      const result = response();
      return Promise.resolve(result);
    },
  });
  return { client, requests, onUnauthorized };
}

describe('api client', () => {
  it('sends the access token and returns the body', async () => {
    const { client, requests } = clientWith(() => json([{ id: '1', name: 'CV' }]));

    const cvs = await unwrap(client.GET('/api/v1/cvs'));

    expect(cvs).toEqual([{ id: '1', name: 'CV' }]);
    expect(requests[0]?.url).toBe('https://api.test/api/v1/cvs');
    expect(requests[0]?.headers.get('Authorization')).toBe('Bearer token-1');
  });

  it('sends no Authorization header when signed out', async () => {
    const { client, requests } = clientWith(() => json({ id: 1 }), null);

    await unwrap(client.GET('/api/v1/stages'));

    expect(requests[0]?.headers.has('Authorization')).toBe(false);
  });

  it('throws ApiError with the Problem Details code', async () => {
    const { client } = clientWith(() =>
      json(
        { title: 'Not found', status: 404, code: 'cv_not_found' },
        { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );

    const error = await unwrap(
      client.GET('/api/v1/cvs/{id}', { params: { path: { id: 'x' } } }),
    ).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(404);
    expect((error as ApiError).code).toBe('cv_not_found');
  });

  it('reports rejected tokens and falls back to an http_<status> code', async () => {
    const { client, onUnauthorized } = clientWith(() => new Response(null, { status: 401 }));

    const error = await unwrap(client.GET('/api/v1/me')).catch((e: unknown) => e);

    expect(onUnauthorized).toHaveBeenCalledOnce();
    expect((error as ApiError).code).toBe('http_401');
  });

  it('returns the ETag for optimistic concurrency', async () => {
    const { client } = clientWith(() =>
      json({ id: '1' }, { headers: { ETag: '"00000000000007d1"' } }),
    );

    const result = await unwrapWithETag(
      client.GET('/api/v1/cvs/{id}', { params: { path: { id: '1' } } }),
    );

    expect(result.etag).toBe('"00000000000007d1"');
  });
});
