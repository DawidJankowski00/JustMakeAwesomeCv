import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import { VitePWA } from 'vite-plugin-pwa';
import { defineConfig } from 'vitest/config';

// When started by the Aspire AppHost, the API address is injected through service discovery variables.
const apiTarget =
  process.env.services__api__https__0 ??
  process.env.services__api__http__0 ??
  'https://localhost:7180';

/**
 * The local edition's build (`pnpm build:local`, mode `local-edition`): served by the API from its own origin,
 * so the API address stays the page's origin and sign-in uses the local edition's method.
 */
const localEdition = 'local-edition';

export default defineConfig(({ mode }) => ({
  define:
    mode === localEdition || mode === 'local'
      ? { 'import.meta.env.VITE_AUTH_MODE': JSON.stringify('local') }
      : {},
  plugins: [
    react(),
    tailwindcss(),
    // Guest mode works offline: the app shell is precached, fonts are cached on first use.
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['icon.svg', 'apple-touch-icon.png'],
      manifest: {
        name: 'JustMakeAwsomeCv',
        short_name: 'CV',
        description: 'Create a CV and keep track of your job applications.',
        lang: 'en',
        start_url: '/editor',
        scope: '/',
        display: 'standalone',
        background_color: '#f1f3f7',
        theme_color: '#2f6fed',
        icons: [
          { src: 'icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: 'icon-512.png', sizes: '512x512', type: 'image/png' },
          {
            src: 'icon-maskable-512.png',
            sizes: '512x512',
            type: 'image/png',
            purpose: 'maskable',
          },
        ],
      },
      workbox: {
        globPatterns: ['**/*.{js,css,html,svg,png,ico}'],
        navigateFallbackDenylist: [/^\/api\//, /^\/render\.html/],
        runtimeCaching: [
          {
            urlPattern: ({ url }) =>
              url.pathname.endsWith('.woff2') || url.pathname.endsWith('.woff'),
            handler: 'CacheFirst',
            options: {
              cacheName: 'fonts',
              expiration: { maxEntries: 200, maxAgeSeconds: 60 * 60 * 24 * 365 },
            },
          },
        ],
      },
    }),
  ],
  build: {
    rolldownOptions: {
      input: {
        main: fileURLToPath(new URL('./index.html', import.meta.url)),
        // Standalone CV page for visual tests and the PDF renderer.
        render: fileURLToPath(new URL('./render.html', import.meta.url)),
      },
    },
  },
  server: {
    port: Number(process.env.PORT ?? 5173),
    proxy: {
      '/api': { target: apiTarget, changeOrigin: true, secure: false },
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test-setup.ts'],
    restoreMocks: true,
    // Headroom for lazy route imports and jsdom startup on a busy machine; does not slow normal runs.
    testTimeout: 20_000,
    exclude: ['e2e/**', 'node_modules/**'],
  },
}));
