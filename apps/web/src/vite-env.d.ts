/// <reference types="vite/client" />
/// <reference types="vite-plugin-pwa/client" />

interface ImportMetaEnv {
  /** API origin; empty (default) calls the same origin, which the dev server proxies to the API. */
  readonly VITE_API_URL?: string;
  /** "true" enables development sign-in in a production build (local E2E against a Development API). */
  readonly VITE_DEV_SIGN_IN?: string;
  /** "local" in the local edition's build, where the API on this computer issues the sign-in. */
  readonly VITE_AUTH_MODE?: 'local';
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
