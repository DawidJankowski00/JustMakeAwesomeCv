import { safeReturnPath } from './returnPath';

/** The desktop app's own address (the local edition): it opens the web app signed in, at the given page. */
export function desktopAppLink(returnTo: string): string {
  return `justmakeawsomecv://open-web?return=${encodeURIComponent(safeReturnPath(returnTo))}`;
}

/** Opens the desktop app; the page stays (the browser asks the user first). */
export function openDesktopApp(returnTo: string): void {
  window.location.assign(desktopAppLink(returnTo));
}
