import type { AuthService, AuthUser } from './types';

const STORAGE_KEY = 'jmac:auth:dev';

interface StoredSession {
  accessToken: string;
  expiresAt: string;
  user: AuthUser;
}

function read(): StoredSession | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    const session = raw ? (JSON.parse(raw) as StoredSession) : null;
    return session && Date.parse(session.expiresAt) > Date.now() ? session : null;
  } catch {
    return null;
  }
}

function clear(): void {
  try {
    localStorage.removeItem(STORAGE_KEY);
  } catch {
    // Storage blocked: nothing was stored either.
  }
}

/**
 * Development sign-in: the local API (Development environment only) issues a token for any e-mail.
 * Tokens stop working when the API restarts; the app then asks to sign in again.
 */
export function createDevAuth(apiUrl: string): AuthService {
  // Kept in memory as well, for browsers that block storage.
  let session: StoredSession | null = null;

  return {
    kind: 'development',

    restore: () => {
      session = read();
      return Promise.resolve(session?.user ?? null);
    },

    signIn: async ({ dev }) => {
      if (!dev) {
        throw new Error('Development sign-in needs an e-mail address.');
      }

      const response = await fetch(`${apiUrl}/api/v1/dev/token`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ email: dev.email, name: dev.name ?? null }),
      });
      if (!response.ok) {
        throw new Error(`Development sign-in failed with status ${String(response.status)}.`);
      }

      const token = (await response.json()) as { accessToken: string; expiresAt: string };
      const email = dev.email.trim().toLowerCase();
      const name = dev.name?.trim();
      const user: AuthUser = { email, name: name?.length ? name : email };
      try {
        localStorage.setItem(STORAGE_KEY, JSON.stringify({ ...token, user }));
      } catch {
        // Without storage the session lasts until the page is reloaded.
      }

      session = { ...token, user };
      return user;
    },

    signOut: () => {
      session = null;
      clear();
      return Promise.resolve();
    },

    getToken: () => {
      if (session && Date.parse(session.expiresAt) <= Date.now()) {
        session = null;
      }

      return Promise.resolve(session?.accessToken ?? null);
    },

    forget: () => {
      session = null;
      clear();
    },
  };
}
