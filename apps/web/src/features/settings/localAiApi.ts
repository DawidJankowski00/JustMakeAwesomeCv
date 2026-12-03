import { ApiError } from '../../shared/api';
import { useAuth } from '../../shared/auth';
import { apiUrl } from '../../shared/config';

export interface LocalAiSettings {
  available: boolean;
  configured: boolean;
  dailyRequestQuota: number;
}

export type GeminiKeyTestStatus =
  | 'ok'
  | 'not_configured'
  | 'invalid_key'
  | 'rate_limited'
  | 'unavailable'
  | 'model_unavailable'
  | 'region_unsupported'
  | 'request_rejected'
  | 'provider_error';

export interface LocalAiKeyTestResult {
  ok: boolean;
  status: GeminiKeyTestStatus;
}

interface RawLocalAiSettings {
  configured: boolean;
  dailyRequestQuota: number;
}

interface RawTestResult {
  ok: boolean;
  status: string;
}

function buildUrl(path: string): string {
  const base = apiUrl.replace(/\/+$/, '');
  return `${base}${path}`;
}

async function authHeaders(): Promise<Record<string, string>> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  const token = await useAuth.getState().getToken();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  return headers;
}

async function readError(response: Response): Promise<ApiError> {
  let code = `http_${String(response.status)}`;
  let detail = response.statusText || 'Request failed';
  try {
    const problem = (await response.json()) as { code?: unknown; detail?: unknown };
    if (typeof problem.code === 'string') {
      code = problem.code;
    }
    if (typeof problem.detail === 'string') {
      detail = problem.detail;
    }
  } catch {
    // Non-JSON error body.
  }
  if (response.status === 401) {
    useAuth.getState().expire();
  }
  return new ApiError(response.status, { code, detail });
}

export async function getLocalAiSettings(): Promise<LocalAiSettings> {
  const response = await globalThis.fetch(buildUrl('/api/v1/local/settings/ai'), {
    method: 'GET',
    headers: await authHeaders(),
  });
  if (response.status === 404) {
    return { available: false, configured: false, dailyRequestQuota: 0 };
  }
  if (!response.ok) {
    throw await readError(response);
  }
  const data = (await response.json()) as RawLocalAiSettings;
  return {
    available: true,
    configured: data.configured,
    dailyRequestQuota: data.dailyRequestQuota,
  };
}

export async function updateLocalAiKey(apiKey: string | null): Promise<LocalAiSettings> {
  const headers = await authHeaders();
  headers['Content-Type'] = 'application/json';
  const response = await globalThis.fetch(buildUrl('/api/v1/local/settings/ai'), {
    method: 'PUT',
    headers,
    body: JSON.stringify({ apiKey }),
  });
  if (!response.ok) {
    throw await readError(response);
  }
  const data = (await response.json()) as RawLocalAiSettings;
  return {
    available: true,
    configured: data.configured,
    dailyRequestQuota: data.dailyRequestQuota,
  };
}

const knownStatuses = new Set<GeminiKeyTestStatus>([
  'ok',
  'not_configured',
  'invalid_key',
  'rate_limited',
  'unavailable',
  'model_unavailable',
  'region_unsupported',
  'request_rejected',
  'provider_error',
]);

export async function testLocalAiKey(apiKey: string | null): Promise<LocalAiKeyTestResult> {
  const headers = await authHeaders();
  headers['Content-Type'] = 'application/json';
  const response = await globalThis.fetch(buildUrl('/api/v1/local/settings/ai/test'), {
    method: 'POST',
    headers,
    body: JSON.stringify({ apiKey }),
  });
  if (!response.ok) {
    throw await readError(response);
  }
  const data = (await response.json()) as RawTestResult;
  const status: GeminiKeyTestStatus = knownStatuses.has(data.status as GeminiKeyTestStatus)
    ? (data.status as GeminiKeyTestStatus)
    : 'unavailable';
  return { ok: data.ok, status };
}
