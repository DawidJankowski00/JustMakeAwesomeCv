/// <reference types="vite/client" />
/// <reference types="vite-plugin-pwa/client" />

interface ImportMetaEnv {
  /** API origin; empty (default) calls the same origin, which the dev server proxies to the API. */
  readonly VITE_API_URL?: string;
  /** Entra External ID: client ID of the SPA registration. Without it, development sign-in is used in dev. */
  readonly VITE_AUTH_CLIENT_ID?: string;
  /** Entra External ID authority, e.g. https://<tenant>.ciamlogin.com/<tenant-id>/v2.0. */
  readonly VITE_AUTH_AUTHORITY?: string;
  /** API scopes requested at sign-in, separated by spaces. */
  readonly VITE_AUTH_SCOPES?: string;
  /** "true" enables development sign-in in a production build (local E2E against a Development API). */
  readonly VITE_DEV_SIGN_IN?: string;
  /** "local" in the local edition's build, where the API on this computer issues the sign-in. */
  readonly VITE_AUTH_MODE?: 'local';
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
