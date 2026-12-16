import { Outlet, useRouterState } from '@tanstack/react-router';
import { useSignInWhenSignedOut } from '../auth/useSignInWhenSignedOut';
import { VersionBar } from '../version/VersionBar';
import { MainMenu } from './MainMenu';

/**
 * Frame of every page except the sign-in: the main menu with the page below it. On wide windows the CV creator fills
 * the rest of the window and scrolls its form and preview by itself.
 */
export function MenuLayout() {
  const inCreator = useRouterState({
    select: (s) => /^\/editor(\/|$)/.test(s.location.pathname),
  });

  return (
    <div
      className={`flex min-h-dvh flex-col bg-slate-50 text-slate-900${inCreator ? ' min-[901px]:h-dvh' : ''}`}
    >
      <MainMenu languageChoice={!inCreator} />
      <VersionBar />
      <Outlet />
    </div>
  );
}

/** Pages of the account: go to the sign-in page when the session ends. */
export function AppLayout() {
  useSignInWhenSignedOut();

  return (
    <main className="mx-auto w-full max-w-6xl px-4 py-8">
      <Outlet />
    </main>
  );
}
