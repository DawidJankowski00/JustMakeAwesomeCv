import { defineConfig } from 'vitest/config';
import { WxtVitest } from 'wxt/testing/vitest-plugin';
import { defineBuildConfig, readBuildConfig } from './build-config.ts';

export default defineConfig({
  // Builds with the wxt.config.ts settings and an in-memory `browser` (fakeBrowser).
  plugins: [WxtVitest()],
  // Tests always use the default (local development) configuration.
  define: defineBuildConfig(readBuildConfig({})),
  test: {
    environment: 'happy-dom',
    include: ['test/**/*.test.{ts,tsx}'],
    setupFiles: ['./test/setup.ts'],
    restoreMocks: true,
    unstubGlobals: true,
  },
});
