import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// When started by the Aspire AppHost, the API address is injected through service discovery variables.
const apiTarget =
  process.env.services__api__https__0 ??
  process.env.services__api__http__0 ??
  'https://localhost:7180';

export default defineConfig({
  plugins: [react(), tailwindcss()],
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
  },
});
