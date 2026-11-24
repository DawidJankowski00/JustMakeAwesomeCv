import type { ExtensionConfig } from './src/shared/config';

const DEFAULT_LOCAL_API_URL = 'http://127.0.0.1:47820';
const origin = (value: string) => new URL(value).origin;

/**
 * Build configuration from environment variables (the API host is the only non-portal host the
 * extension may call). Used by the build (wxt.config.ts) and the tests (vitest.config.ts).
 */
export function readBuildConfig(env: NodeJS.ProcessEnv = process.env): ExtensionConfig {
  const value = (name: string, fallback = '') => {
    const text = env[name]?.trim() ?? '';
    return text.length > 0 ? text : fallback;
  };
  const rawAuth = value('JMAC_AUTH', 'development');
  const auth: ExtensionConfig['auth'] =
    rawAuth === 'entra' ? 'entra' : rawAuth === 'local' ? 'local' : 'development';
  const config: ExtensionConfig = {
    apiUrl: origin(
      value('JMAC_API_URL', auth === 'local' ? DEFAULT_LOCAL_API_URL : 'http://localhost:5180'),
    ),
    webUrl: origin(
      value('JMAC_WEB_URL', auth === 'local' ? DEFAULT_LOCAL_API_URL : 'http://localhost:5173'),
    ),
    auth,
    entraClientId: value('JMAC_ENTRA_CLIENT_ID'),
    // https://<subdomain>.ciamlogin.com/<tenant-id>; a trailing /v2.0 (the issuer form) is dropped.
    entraAuthority: value('JMAC_ENTRA_AUTHORITY')
      .replace(/\/+$/, '')
      .replace(/\/v2\.0$/, ''),
    entraScopes: value('JMAC_ENTRA_SCOPES'),
  };

  if (config.auth === 'entra' && (!config.entraClientId || !config.entraAuthority)) {
    throw new Error('JMAC_AUTH=entra needs JMAC_ENTRA_CLIENT_ID and JMAC_ENTRA_AUTHORITY.');
  }

  return config;
}

export const defineBuildConfig = (config: ExtensionConfig) => ({
  __JMAC_CONFIG__: JSON.stringify(config),
});
