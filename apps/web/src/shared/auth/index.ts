import { create } from 'zustand';
import { apiUrl } from '../config';
import { createDevAuth } from './devAuth';
import { createLocalAuth, LocalTicketExchangeError } from './localAuth';
import type { AuthService, AuthUser, DevSignInInput } from './types';

export type { AuthService, AuthUser, DevSignInInput };

/** Picks the sign-in method from the build configuration; null when accounts are not available. */
export function createAuthService(env: ImportMetaEnv = import.meta.env): AuthService | null {
  if (env.VITE_AUTH_MODE === 'local' || env.MODE === 'local' || env.MODE === 'local-edition') {
    return createLocalAuth(apiUrl);
  }

  return env.DEV || env.VITE_DEV_SIGN_IN === 'true' ? createDevAuth(apiUrl) : null;
}

export type AuthStatus = 'loading' | 'signedOut' | 'signedIn' | 'unavailable';

interface AuthState {
  status: AuthStatus;
  user: AuthUser | null;
  service: AuthService | null;
  /** True when the API rejected the token, so the sign-in page can explain why it is shown. */
  expired: boolean;
  /** True when exchanging a one-time local ticket failed (expired or already used). */
  ticketFailed: boolean;
  init: () => Promise<void>;
  signIn: (returnTo: string, dev?: DevSignInInput, ticket?: string) => Promise<void>;
  signOut: () => Promise<void>;
  getToken: () => Promise<string | null>;
  /** Another tab signed in (or the session was stored since): use that session. */
  recheck: () => Promise<void>;
  /** The API answered 401: the session is over. */
  expire: () => void;
}

let ready: Promise<void> | undefined;

export const useAuth = create<AuthState>()((setState, getState) => ({
  status: 'loading',
  user: null,
  service: null,
  expired: false,
  ticketFailed: false,

  init: () =>
    (ready ??= (async () => {
      const service = getState().service ?? createAuthService();
      if (!service) {
        setState({ status: 'unavailable', service: null });
        return;
      }

      try {
        const user = await service.restore();
        setState({ service, user, status: user ? 'signedIn' : 'signedOut', ticketFailed: false });
      } catch (error) {
        setState({
          service,
          user: null,
          status: 'signedOut',
          ticketFailed: error instanceof LocalTicketExchangeError,
        });
      }
    })()),

  signIn: async (returnTo, dev, ticket) => {
    const { service } = getState();
    if (!service) {
      return;
    }

    try {
      const user = await service.signIn({
        returnTo,
        ...(dev ? { dev } : {}),
        ...(ticket ? { ticket } : {}),
      });
      if (user) {
        setState({ user, status: 'signedIn', expired: false, ticketFailed: false });
      }
    } catch (error) {
      if (error instanceof LocalTicketExchangeError) {
        setState({ ticketFailed: true });
      }

      throw error;
    }
  },

  signOut: async () => {
    const { service } = getState();
    setState({ user: null, status: 'signedOut', expired: false, ticketFailed: false });
    await service?.signOut();
  },

  getToken: async () => (await getState().service?.getToken()) ?? null,

  recheck: async () => {
    const { service, status } = getState();
    if (!service || status !== 'signedOut') {
      return;
    }

    const user = await service.restore().catch(() => null);
    if (user && getState().status === 'signedOut') {
      setState({ user, status: 'signedIn', expired: false, ticketFailed: false });
    }
  },

  expire: () => {
    const { service, status } = getState();
    if (status !== 'signedIn') {
      return;
    }

    // The API rejected the token: whatever the sign-in method, the user has to sign in again.
    service?.forget();
    setState({ user: null, status: 'signedOut', expired: true, ticketFailed: false });
  },
}));

/** Resolves once the stored session has been restored (used by route guards). */
export function authReady(): Promise<void> {
  return useAuth.getState().init();
}

/** Replaces the sign-in method and resets the session (tests). */
export function resetAuth(service: AuthService | null = null): void {
  ready = undefined;
  useAuth.setState({ status: 'loading', user: null, service, expired: false, ticketFailed: false });
}
