import type { AuthService, AuthUser } from './types';

export const STORAGE_KEY = 'jmac:auth:local';

interface StoredLocalSession {
  accessToken: string;
  expiresAt: string;
  clientId?: string;
  user: AuthUser;
}

interface TicketExchangeResponse {
  accessToken: string;
  expiresAt: string;
  clientId?: string;
}

/** Raised when exchanging a one-time ticket from the URL fragment fails (expired, reused, or rate-limited). */
export class LocalTicketExchangeError extends Error {
  readonly status: number;

  constructor(status: number) {
    super(`Local ticket exchange failed with status ${String(status)}.`);
    this.name = 'LocalTicketExchangeError';
    this.status = status;
  }
}

/** Extracts a non-empty `ticket` value from a URL hash fragment (e.g. `#ticket=abc` or `#foo=1&ticket=abc`). */
export function extractTicketFromHash(hash: string): string | null {
  const raw = hash.startsWith('#') ? hash.slice(1) : hash;
  if (!raw) {
    return null;
  }

  const params = new URLSearchParams(raw);
  const ticket = params.get('ticket')?.trim();
  return ticket && ticket.length > 0 ? ticket : null;
}

/** Removes the URL fragment from the address bar so a one-time ticket is never left in browser history. */
export function stripUrlHash(): void {
  if (typeof window === 'undefined' || !window.location.hash) {
    return;
  }

  window.history.replaceState(null, '', `${window.location.pathname}${window.location.search}`);
}

function readStoredSession(): StoredLocalSession | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) {
      return null;
    }

    const session = JSON.parse(raw) as StoredLocalSession;
    if (!session.accessToken || Date.parse(session.expiresAt) <= Date.now()) {
      clearStoredSession();
      return null;
    }

    return session;
  } catch {
    return null;
  }
}

function saveStoredSession(session: StoredLocalSession): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(session));
  } catch {
    // Without storage the session lasts until the page is reloaded.
  }
}

function clearStoredSession(): void {
  try {
    localStorage.removeItem(STORAGE_KEY);
  } catch {
    // Storage blocked: nothing was stored either.
  }
}

function decodeUserFromJwt(accessToken: string): AuthUser {
  try {
    const parts = accessToken.split('.');
    if (parts.length < 2 || !parts[1]) {
      return { name: 'Local User', email: '' };
    }

    const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
    const bytes = Uint8Array.from(atob(padded), (ch) => ch.charCodeAt(0));
    const payload = JSON.parse(new TextDecoder().decode(bytes)) as {
      name?: unknown;
      email?: unknown;
    };
    const name =
      typeof payload.name === 'string' && payload.name.trim() ? payload.name.trim() : 'Local User';
    const email = typeof payload.email === 'string' ? payload.email.trim() : '';
    return { name, email };
  } catch {
    return { name: 'Local User', email: '' };
  }
}

function browserClientName(): string {
  if (typeof navigator === 'undefined' || !navigator.userAgent) {
    return 'Browser';
  }

  const ua = navigator.userAgent;
  if (ua.includes('Edg/')) {
    return 'Microsoft Edge';
  }

  if (ua.includes('Firefox/')) {
    return 'Firefox';
  }

  if (ua.includes('Chrome/')) {
    return 'Chrome';
  }

  if (ua.includes('Safari/')) {
    return 'Safari';
  }

  return 'Browser';
}

/**
 * Local edition sign-in: the desktop app opens `/signin#ticket=<one-time-ticket>`; the web app exchanges
 * the ticket for a revocable 30-day browser token, strips the fragment from the URL, and stores the token
 * in `localStorage`.
 */
export function createLocalAuth(apiUrl: string): AuthService {
  let session: StoredLocalSession | null = null;

  async function exchangeTicket(ticket: string): Promise<AuthUser> {
    const response = await fetch(`${apiUrl}/api/v1/local/tickets/exchange`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ticket, name: browserClientName() }),
    });
    if (!response.ok) {
      throw new LocalTicketExchangeError(response.status);
    }

    const token = (await response.json()) as TicketExchangeResponse;
    const user = decodeUserFromJwt(token.accessToken);
    const next: StoredLocalSession = {
      accessToken: token.accessToken,
      expiresAt: token.expiresAt,
      ...(token.clientId ? { clientId: token.clientId } : {}),
      user,
    };
    session = next;
    saveStoredSession(next);
    return user;
  }

  return {
    kind: 'local',

    restore: async () => {
      const hashTicket =
        typeof window !== 'undefined' ? extractTicketFromHash(window.location.hash) : null;
      if (hashTicket) {
        stripUrlHash();
        return await exchangeTicket(hashTicket);
      }

      session = readStoredSession();
      return session?.user ?? null;
    },

    signIn: async ({ ticket }) => {
      const resolvedTicket =
        ticket ??
        (typeof window !== 'undefined' ? extractTicketFromHash(window.location.hash) : null);
      if (!resolvedTicket) {
        return null;
      }

      stripUrlHash();
      return await exchangeTicket(resolvedTicket);
    },

    signOut: () => {
      session = null;
      clearStoredSession();
      return Promise.resolve();
    },

    getToken: () => {
      if (session && Date.parse(session.expiresAt) <= Date.now()) {
        session = null;
        clearStoredSession();
      }

      return Promise.resolve(session?.accessToken ?? null);
    },

    forget: () => {
      session = null;
      clearStoredSession();
    },
  };
}
