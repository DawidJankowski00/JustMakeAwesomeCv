/** Build configuration, set from environment variables in wxt.config.ts. */
export interface ExtensionConfig {
  /** API origin; the only host the extension calls besides the sign-in authority. */
  apiUrl: string;
  /** Web app origin, for links to saved offers. */
  webUrl: string;
  /** `development`: the sign-in of a local Development API; `entra`: Entra External ID with PKCE. */
  auth: 'development' | 'entra';
  entraClientId: string;
  entraAuthority: string;
  /** Space-separated API scopes requested at sign-in. */
  entraScopes: string;
}

declare const __JMAC_CONFIG__: ExtensionConfig;

export const config: ExtensionConfig = __JMAC_CONFIG__;
