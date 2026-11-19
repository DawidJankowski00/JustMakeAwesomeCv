import type { IPublicClientApplication } from '@azure/msal-browser';
import type { AuthService, AuthUser } from './types';

export interface MsalSettings {
  clientId: string;
  authority: string;
  scopes: string[];
}

/** Microsoft Entra External ID through MSAL (authorization code + PKCE, redirect flow). */
export function createMsalAuth(settings: MsalSettings): AuthService {
  let app: Promise<IPublicClientApplication> | undefined;

  // MSAL is loaded only when an account is used, so guest mode does not download it.
  const getApp = () =>
    (app ??= import('@azure/msal-browser').then(async (msal) => {
      const instance = new msal.PublicClientApplication({
        auth: {
          clientId: settings.clientId,
          authority: settings.authority,
          knownAuthorities: [new URL(settings.authority).host],
          redirectUri: `${window.location.origin}/signin`,
          postLogoutRedirectUri: window.location.origin,
        },
        cache: { cacheLocation: msal.BrowserCacheLocation.LocalStorage },
      });
      await instance.initialize();
      return instance;
    }));

  const toUser = (account: { name?: string; username: string }): AuthUser => ({
    name: account.name ?? account.username,
    email: account.username,
  });

  return {
    kind: 'msal',

    restore: async () => {
      const instance = await getApp();
      const result = await instance.handleRedirectPromise();
      const account = result?.account ?? instance.getAllAccounts()[0] ?? null;
      instance.setActiveAccount(account);
      return account ? toUser(account) : null;
    },

    signIn: async ({ returnTo }) => {
      const instance = await getApp();
      await instance.loginRedirect({ scopes: settings.scopes, redirectStartPage: returnTo });
      return null;
    },

    signOut: async () => {
      const instance = await getApp();
      await instance.logoutRedirect();
    },

    getToken: async () => {
      const instance = await getApp();
      const account = instance.getActiveAccount();
      if (!account) {
        return null;
      }

      try {
        const result = await instance.acquireTokenSilent({ scopes: settings.scopes, account });
        return result.accessToken;
      } catch (error) {
        const msal = await import('@azure/msal-browser');
        if (error instanceof msal.InteractionRequiredAuthError) {
          await instance.acquireTokenRedirect({ scopes: settings.scopes, account });
        }

        return null;
      }
    },

    forget: () => {
      // A token the API rejected: stop sending it; signing in again picks the account anew.
      void app?.then((instance) => {
        instance.setActiveAccount(null);
      });
    },
  };
}
