/** Default TCP port of the local edition API on 127.0.0.1. */
export const DEFAULT_LOCAL_PORT = 47820;

export const localOrigin = (port: number): string => `http://127.0.0.1:${String(port)}`;

/** Build configuration, set from environment variables in wxt.config.ts. */
export interface ExtensionConfig {
  /** API origin; the only host the extension calls besides the sign-in authority. */
  apiUrl: string;
  /** Web app origin, for links to saved offers. */
  webUrl: string;
  /** `development`: Development API; `entra`: Entra External ID; `local`: local edition pairing. */
  auth: 'development' | 'entra' | 'local';
  entraClientId: string;
  entraAuthority: string;
  /** Space-separated API scopes requested at sign-in. */
  entraScopes: string;
}

declare const __JMAC_CONFIG__: ExtensionConfig;

export const config: ExtensionConfig = __JMAC_CONFIG__;
