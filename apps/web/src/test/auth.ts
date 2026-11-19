import { resetAuth, type AuthService, type AuthUser } from '../shared/auth';

/** A signed-in (or signed-out) session without an identity provider. */
export function fakeAuth(user: AuthUser | null = { name: 'Test User', email: 'test@example.com' }) {
  let current = user;
  const service: AuthService = {
    kind: 'development',
    restore: () => Promise.resolve(current),
    signIn: ({ dev }) => {
      current = { name: dev?.name ?? 'Test User', email: dev?.email ?? 'test@example.com' };
      return Promise.resolve(current);
    },
    signOut: () => {
      current = null;
      return Promise.resolve();
    },
    getToken: () => Promise.resolve(current ? 'test-token' : null),
    forget: () => {
      current = null;
    },
  };
  resetAuth(service);
  return service;
}
