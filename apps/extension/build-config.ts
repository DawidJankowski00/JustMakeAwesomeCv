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
  const auth: ExtensionConfig['auth'] = rawAuth === 'local' ? 'local' : 'development';
  return {
    apiUrl: origin(
      value('JMAC_API_URL', auth === 'local' ? DEFAULT_LOCAL_API_URL : 'http://localhost:5180'),
    ),
    webUrl: origin(
      value('JMAC_WEB_URL', auth === 'local' ? DEFAULT_LOCAL_API_URL : 'http://localhost:5173'),
    ),
    auth,
  };
}

/**
 * The manifest's version: the release's (`JMAC_VERSION`), as the numbers Chrome accepts, so a browser that
 * is open during an app update can tell the new files from the old ones; package.json's otherwise.
 */
export function manifestVersion(env: NodeJS.ProcessEnv = process.env): string | undefined {
  return /^\d{1,5}(\.\d{1,5}){1,3}(?=$|[-+])/.exec(env.JMAC_VERSION?.trim() ?? '')?.[0];
}

export const defineBuildConfig = (config: ExtensionConfig) => ({
  __JMAC_CONFIG__: JSON.stringify(config),
});
