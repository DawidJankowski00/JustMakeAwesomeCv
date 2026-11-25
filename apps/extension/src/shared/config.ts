/** Default TCP port of the local edition API on 127.0.0.1. */
export const DEFAULT_LOCAL_PORT = 47820;

export const localOrigin = (port: number): string => `http://127.0.0.1:${String(port)}`;

/** Build configuration, set from environment variables in wxt.config.ts. */
export interface ExtensionConfig {
  /** API origin; the only host the extension calls. */
  apiUrl: string;
  /** Web app origin, for links to saved offers. */
  webUrl: string;
  /** `development`: Development API; `local`: local edition pairing. */
  auth: 'development' | 'local';
}

declare const __JMAC_CONFIG__: ExtensionConfig;

export const config: ExtensionConfig = __JMAC_CONFIG__;
