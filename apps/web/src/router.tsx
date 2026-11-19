import {
  createRootRoute,
  createRoute,
  createRouter,
  lazyRouteComponent,
  Outlet,
  redirect,
} from '@tanstack/react-router';
import { SignInPage } from './features/account/SignInPage';
import { LandingPage } from './features/landing/LandingPage';
import { authReady, useAuth } from './shared/auth';
import { safeReturnPath } from './shared/auth/returnPath';
import { AppLayout } from './shared/ui/AppLayout';

const rootRoute = createRootRoute({ component: Outlet });

/** Pages of the account: wait for the stored session, otherwise go to the sign-in page. */
async function requireAccount({ location }: { location: { href: string } }) {
  await authReady();
  if (useAuth.getState().status !== 'signedIn') {
    // eslint-disable-next-line @typescript-eslint/only-throw-error -- the router's redirect API
    throw redirect({ to: '/signin', search: { redirect: location.href } });
  }
}

const landingRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/',
  component: LandingPage,
});

const signInRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/signin',
  validateSearch: (search: Record<string, unknown>): { redirect?: string } =>
    typeof search.redirect === 'string' ? { redirect: safeReturnPath(search.redirect) } : {},
  component: function SignInRoute() {
    const { redirect: returnTo } = signInRoute.useSearch();
    return <SignInPage redirect={returnTo} />;
  },
});

const editorRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/editor',
  // The editor and its 41 templates are loaded only when needed.
  component: lazyRouteComponent(() => import('./features/cv-editor/EditorPage'), 'EditorPage'),
});

const cloudEditorRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/editor/$cvId',
  beforeLoad: requireAccount,
  component: lazyRouteComponent(
    () => import('./features/cv-editor/CloudEditorPage'),
    'CloudEditorRoute',
  ),
});

const accountRoute = createRoute({
  getParentRoute: () => rootRoute,
  id: 'account',
  beforeLoad: requireAccount,
  component: AppLayout,
});

const cvsRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/cvs',
  component: lazyRouteComponent(() => import('./features/cv-library/CvListPage'), 'CvListPage'),
});

export const routeTree = rootRoute.addChildren([
  landingRoute,
  signInRoute,
  editorRoute,
  cloudEditorRoute,
  accountRoute.addChildren([cvsRoute]),
]);

export const router = createRouter({ routeTree, defaultPreload: 'intent' });

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router;
  }
}
