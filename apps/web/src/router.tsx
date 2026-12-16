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
import { isProfileSection, type ProfileSection } from './features/profile/sections';
import { authReady, useAuth } from './shared/auth';
import { safeReturnPath } from './shared/auth/returnPath';
import { AppLayout, MenuLayout } from './shared/ui/AppLayout';

const rootRoute = createRootRoute({ component: Outlet });

/** Pages of the account: wait for the stored session, otherwise go to the sign-in page. */
async function requireAccount({ location }: { location: { href: string } }) {
  await authReady();
  if (useAuth.getState().status !== 'signedIn') {
    // eslint-disable-next-line @typescript-eslint/only-throw-error -- the router's redirect API
    throw redirect({ to: '/signin', search: { redirect: location.href } });
  }
}

/** Every page except the sign-in has the main menu. */
const menuRoute = createRoute({
  getParentRoute: () => rootRoute,
  id: 'menu',
  component: MenuLayout,
});

const landingRoute = createRoute({
  getParentRoute: () => menuRoute,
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
  getParentRoute: () => menuRoute,
  path: '/editor',
  validateSearch: (search: Record<string, unknown>): { app?: 'save' | 'open' | 'generated' } =>
    search.app === 'save' || search.app === 'open' || search.app === 'generated'
      ? { app: search.app }
      : {},
  // The editor and its 41 templates are loaded only when needed.
  component: lazyRouteComponent(() => import('./features/cv-editor/EditorPage'), 'EditorPage'),
});

const cloudEditorRoute = createRoute({
  getParentRoute: () => menuRoute,
  path: '/editor/$cvId',
  // Set by "Save and download PDF"; the editor removes it once it has printed.
  validateSearch: (search: Record<string, unknown>): { print?: true } =>
    search.print === true ? { print: true } : {},
  beforeLoad: requireAccount,
  component: lazyRouteComponent(
    () => import('./features/cv-editor/CloudEditorPage'),
    'CloudEditorRoute',
  ),
});

const accountRoute = createRoute({
  getParentRoute: () => menuRoute,
  id: 'account',
  beforeLoad: requireAccount,
  component: AppLayout,
});

const cvsRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/cvs',
  component: lazyRouteComponent(() => import('./features/cv-library/CvListPage'), 'CvListPage'),
});

const offersRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/offers',
  component: lazyRouteComponent(() => import('./features/offers/OffersPage'), 'OffersPage'),
});

const boardRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/offers/board',
  component: lazyRouteComponent(() => import('./features/offers/BoardPage'), 'BoardPage'),
});

const newOfferRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/offers/new',
  validateSearch: (search: Record<string, unknown>): { url?: string } =>
    typeof search.url === 'string' ? { url: search.url.slice(0, 2000) } : {},
  component: lazyRouteComponent(() => import('./features/offers/NewOfferPage'), 'NewOfferRoute'),
});

const offerRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/offers/$offerId',
  component: lazyRouteComponent(() => import('./features/offers/OfferPage'), 'OfferRoute'),
});

const tailorRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/offers/$offerId/tailor',
  validateSearch: (search: Record<string, unknown>): { draft?: string } =>
    typeof search.draft === 'string' && /^[0-9a-f-]{36}$/i.test(search.draft)
      ? { draft: search.draft }
      : {},
  component: lazyRouteComponent(() => import('./features/offers/TailorPage'), 'TailorRoute'),
});

const profileRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/profile',
  validateSearch: (
    search: Record<string, unknown>,
  ): { section?: ProfileSection; open?: string } => ({
    ...(isProfileSection(search.section) ? { section: search.section } : {}),
    ...(typeof search.open === 'string' ? { open: search.open } : {}),
  }),
  component: lazyRouteComponent(() => import('./features/profile/ProfilePage'), 'ProfileRoute'),
});

const statsRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/stats',
  component: lazyRouteComponent(() => import('./features/stats/StatsPage'), 'StatsPage'),
});

const settingsRoute = createRoute({
  getParentRoute: () => accountRoute,
  path: '/settings',
  component: lazyRouteComponent(() => import('./features/settings/SettingsPage'), 'SettingsPage'),
});

export const routeTree = rootRoute.addChildren([
  signInRoute,
  menuRoute.addChildren([
    landingRoute,
    editorRoute,
    cloudEditorRoute,
    accountRoute.addChildren([
      cvsRoute,
      offersRoute,
      boardRoute,
      newOfferRoute,
      offerRoute,
      tailorRoute,
      profileRoute,
      statsRoute,
      settingsRoute,
    ]),
  ]),
]);

export const router = createRouter({ routeTree, defaultPreload: 'intent' });

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router;
  }
}
