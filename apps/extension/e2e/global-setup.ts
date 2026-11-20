import { execSync } from 'node:child_process';
import { MOCK_API_PORT } from './mockApi';

/** Builds the extension against the mock API (the API origin is fixed at build time). */
export default function globalSetup() {
  execSync('pnpm exec wxt build', {
    stdio: 'inherit',
    env: {
      ...process.env,
      JMAC_API_URL: `http://localhost:${String(MOCK_API_PORT)}`,
      JMAC_WEB_URL: 'http://localhost:5173',
      JMAC_AUTH: 'development',
    },
  });
}
