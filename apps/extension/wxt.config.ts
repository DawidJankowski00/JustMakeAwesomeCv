import tailwindcss from '@tailwindcss/vite';
import { defineConfig } from 'wxt';
import { defineBuildConfig, readBuildConfig } from './build-config.ts';

/**
 * Public half of the development key: it fixes the unpacked extension's ID
 * (jcjjajnknigjogdgigefgijfmhfccgha), so the sign-in redirect URI stays the same. It is not a secret.
 * Store builds (JMAC_STORE=1) leave it out; the store assigns the ID.
 */
const DEV_KEY =
  'MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAoA3T+n/OD/MXLNOy+6Qppg1WlXAAfk0+o/uswvJv7ipQ8wXnqRKLdiU2WScLsRZA+Mzz1AmTOVQ/s+feuuUGXiWkbrGJd04qHS4/B3kimZc7jn6L9KAWAH1zCidDYjvfJN9GA53T6YBvpsHfllBlNopthI5gNCTYWadpLW1fhmD8Uh3OVfJgC9nueH3fTNlA0d2L1PWowQAJwzNyKAh5I0mUbQcA1htZPImLwmarBVmFAKMH+YxSfb5kP54sp3tn/tYuVNuoa0NBsCRADb1AAq+1w3QbDZGbuuGa2V4viS4o99Gnj8HsgThXqT1jU27Sr1e2YA0NmRkUO/hZgdEENwIDAQAB';

const origin = (value: string) => new URL(value).origin;
const configFor = (mode?: string) =>
  readBuildConfig(
    mode === 'local-edition' || process.env.JMAC_AUTH === 'local'
      ? { ...process.env, JMAC_AUTH: 'local' }
      : process.env,
  );

export default defineConfig({
  srcDir: 'src',
  // Explicit imports everywhere (no auto-imported globals).
  imports: false,
  modules: ['@wxt-dev/module-react'],
  vite: (env) => ({
    plugins: [tailwindcss()],
    define: defineBuildConfig(configFor(env.mode)),
  }),
  manifest: (env) => {
    const config = configFor(env.mode);
    const local = config.auth === 'local';
    return {
      name: 'JustMakeAwsomeCv',
      description: 'Save the job offer you are viewing to JustMakeAwsomeCv.',
      // Only what the extension uses: no tabs, history, cookies, webRequest or <all_urls>.
      // Local builds pair via code instead of browser.identity, so they drop the identity permission.
      permissions: local
        ? ['storage', 'sidePanel', 'contextMenus', 'alarms']
        : ['storage', 'identity', 'sidePanel', 'contextMenus', 'alarms'],
      host_permissions: local
        ? ['http://127.0.0.1/*']
        : [
            `${config.apiUrl}/*`,
            // The token endpoint of the sign-in authority (Entra builds only).
            ...(config.auth === 'entra' ? [`${origin(config.entraAuthority)}/*`] : []),
          ],
      commands: {
        'save-offer': {
          suggested_key: { default: 'Alt+Shift+S' },
          description: 'Save the job offer on this page',
        },
      },
      ...(process.env.JMAC_STORE === '1' ? {} : { key: DEV_KEY }),
    };
  },
  webExt: { disabled: true },
});
