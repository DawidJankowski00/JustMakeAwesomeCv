import { QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider } from '@tanstack/react-router';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { registerSW } from 'virtual:pwa-register';
import './i18n';
import './index.css';
import { router } from './router';
import { queryClient } from './shared/api';
import { checkVersion } from './shared/version/appVersion';

registerSW({
  immediate: true,
  // The stored app changed, maybe from another tab: refresh only when this page is old and nothing on it is lost.
  onNeedReload: () => void checkVersion(),
});

const root = document.getElementById('root');
if (!root) {
  throw new Error('Root element #root not found.');
}

createRoot(root).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  </StrictMode>,
);
