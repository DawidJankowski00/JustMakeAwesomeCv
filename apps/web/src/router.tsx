import {
  createRootRoute,
  createRoute,
  createRouter,
  lazyRouteComponent,
  Outlet,
} from '@tanstack/react-router';
import { LandingPage } from './features/landing/LandingPage';

const rootRoute = createRootRoute({ component: Outlet });

const landingRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/',
  component: LandingPage,
});

const editorRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/editor',
  // The editor and its 41 templates are loaded only when needed.
  component: lazyRouteComponent(() => import('./features/cv-editor/EditorPage'), 'EditorPage'),
});

export const routeTree = rootRoute.addChildren([landingRoute, editorRoute]);

export const router = createRouter({ routeTree, defaultPreload: 'intent' });

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router;
  }
}
