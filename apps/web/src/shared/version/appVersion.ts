import { create } from 'zustand';
import { useAuth } from '../auth';

/** The web app the server has now differs from the one that runs in this tab, or the server does not answer. */
interface AppVersionState {
  /** The newer version on the server (the address of its entry script), or null. */
  ready: string | null;
  refreshing: boolean;
  /** The server stopped answering; the page asks again until it does. */
  unreachable: boolean;
  /** Grows every time the server answers again after it did not. */
  reconnects: number;
}

export const useAppVersion = create<AppVersionState>()(() => ({
  ready: null,
  refreshing: false,
  unreachable: false,
  reconnects: 0,
}));

const RETRY_MS = 2_000;
const CHECK_TIMEOUT_MS = 5_000;
/** The service worker downloads the whole app before it takes over. */
const WORKER_TIMEOUT_MS = 20_000;
const REFRESHED_KEY = 'jmac:refreshedTo';

/** The address of a page's entry script. The build puts a hash of everything it loads into its name. */
function entryOf(page: Document): string | null {
  const script = page.querySelector('script[type="module"][src]');
  const src = script?.getAttribute('src');
  return src ? new URL(src, window.location.origin).pathname : null;
}

const runningEntry = entryOf(document);

/** What differs in tests: there is no built page, no service worker and no way to reload. */
export const platform = {
  runningEntry: () => runningEntry,
  reload: () => {
    window.location.reload();
  },
  updateWorker: () => updateServiceWorker(),
};

/** Set when something was typed, chosen or pressed on this page: it may hold changes that are not saved. */
let touched = false;
/** Requests that change data are running. */
let isBusy: () => boolean = () => false;
/** Ways to keep the unsaved changes of the open page over a refresh (the drafts of the CV creator). */
const keepers = new Set<() => Promise<boolean>>();

/**
 * Registers a way to keep the unsaved changes of the open page over a refresh; it answers false when they cannot be
 * kept. Returns the function that removes it.
 */
export function keepOnRefresh(keep: () => Promise<boolean>): () => void {
  keepers.add(keep);
  return () => {
    keepers.delete(keep);
  };
}

/** True when a refresh now loses nothing: the changes of the page are kept, or nothing was changed on it. */
export async function isSafeToRefresh(): Promise<boolean> {
  if (isBusy()) {
    return false;
  }

  if (keepers.size === 0) {
    return !touched;
  }

  return (await Promise.all([...keepers].map((keep) => keep()))).every(Boolean);
}

/** A changed page counts as changed until it is left: only the page itself knows what it has saved. */
export function pageChanged(): void {
  touched = true;
}

export function pageLeft(): void {
  touched = false;
}

/** One automatic refresh for every new version: if it did not bring it, the next one is the user's. */
function refreshedAlready(entry: string): boolean {
  try {
    if (sessionStorage.getItem(REFRESHED_KEY) === entry) {
      return true;
    }

    sessionStorage.setItem(REFRESHED_KEY, entry);
    return false;
  } catch {
    // Without the mark a page that stays old would refresh for ever.
    return true;
  }
}

/** The service worker answers page addresses with the app it stored: it has to have the new one before the reload. */
async function updateServiceWorker(): Promise<void> {
  if (!('serviceWorker' in navigator)) {
    return;
  }

  const registration = await navigator.serviceWorker.getRegistration();
  await registration?.update();
  const worker = registration?.installing ?? registration?.waiting;
  if (!worker) {
    return;
  }

  await new Promise<void>((resolve) => {
    const done = () => {
      if (worker.state === 'activated' || worker.state === 'redundant') {
        clearTimeout(timer);
        worker.removeEventListener('statechange', done);
        resolve();
      }
    };
    const timer = setTimeout(() => {
      worker.removeEventListener('statechange', done);
      resolve();
    }, WORKER_TIMEOUT_MS);
    worker.addEventListener('statechange', done);
    done();
  });
}

/**
 * Loads the new version. Preparing it takes a moment in which the user may go on working: an automatic refresh is
 * then given up, and one asked for by the user too when it would lose something they did not agree to lose.
 * Answers false when it was given up.
 */
export async function refreshPage({ automatic = false, mayLose = false } = {}): Promise<boolean> {
  if (useAppVersion.getState().refreshing) {
    return true;
  }

  useAppVersion.setState({ refreshing: true });
  try {
    await platform.updateWorker();
  } catch {
    // The reload shows what there is; a page that stays old says so again.
  }

  // Once more just before the reload: the creator stores what was typed meanwhile.
  const safe = await isSafeToRefresh();
  if ((automatic && touched) || (!safe && !mayLose)) {
    useAppVersion.setState({ refreshing: false });
    return false;
  }

  platform.reload();
  return true;
}

let checking: Promise<void> | undefined;
let retry: ReturnType<typeof setTimeout> | undefined;

async function check(): Promise<void> {
  const running = platform.runningEntry();
  if (!running) {
    return;
  }

  let entry: string | null;
  try {
    // The query keeps the service worker from answering with the page it stored.
    const response = await fetch(`/index.html?check=${String(Date.now())}`, {
      cache: 'no-store',
      signal: AbortSignal.timeout(CHECK_TIMEOUT_MS),
    });
    entry = response.ok
      ? entryOf(new DOMParser().parseFromString(await response.text(), 'text/html'))
      : null;
  } catch {
    // Without an account the creator works on its own, so a guest is not told.
    if (useAuth.getState().status === 'signedIn') {
      useAppVersion.setState({ unreachable: true });
      clearTimeout(retry);
      retry = setTimeout(() => void checkVersion(), RETRY_MS);
    } else {
      useAppVersion.setState({ unreachable: false });
    }

    return;
  }

  clearTimeout(retry);
  const { unreachable, reconnects, refreshing } = useAppVersion.getState();
  if (unreachable) {
    useAppVersion.setState({ unreachable: false, reconnects: reconnects + 1 });
  }

  if (!entry || refreshing) {
    return;
  }

  if (entry === running) {
    useAppVersion.setState({ ready: null });
    return;
  }

  useAppVersion.setState({ ready: entry });
  if (!touched && (await isSafeToRefresh()) && !refreshedAlready(entry)) {
    await refreshPage({ automatic: true });
  }
}

/** Compares the version that runs in this tab with the one on the server. Calls at the same time share one check. */
export function checkVersion(): Promise<void> {
  return (checking ??= check().finally(() => {
    checking = undefined;
  }));
}

/** Watches for a new version while the app is open. Returns the function that stops it. */
export function watchVersion(options: { isBusy: () => boolean }): () => void {
  isBusy = options.isBusy;
  const onCheck = () => {
    if (document.visibilityState !== 'hidden') {
      void checkVersion();
    }
  };
  const onInput = (event: Event) => {
    const target = event.target instanceof Element ? event.target : null;
    // Everything but the main menu and the bar itself; the windows of the creator are outside its <main>.
    if (!target || target.closest('header, [data-version-bar]')) {
      return;
    }

    // Links only lead to another page; everything else may change this one.
    if (event.type !== 'click' || target.closest('button, label, [role="button"], summary')) {
      pageChanged();
    }
  };

  window.addEventListener('focus', onCheck);
  window.addEventListener('online', onCheck);
  document.addEventListener('visibilitychange', onCheck);
  // A part of the app that is gone from the server: most likely it was updated.
  window.addEventListener('vite:preloadError', onCheck);
  for (const type of ['input', 'change', 'click', 'drop']) {
    document.addEventListener(type, onInput, true);
  }

  return () => {
    isBusy = () => false;
    clearTimeout(retry);
    window.removeEventListener('focus', onCheck);
    window.removeEventListener('online', onCheck);
    document.removeEventListener('visibilitychange', onCheck);
    window.removeEventListener('vite:preloadError', onCheck);
    for (const type of ['input', 'change', 'click', 'drop']) {
      document.removeEventListener(type, onInput, true);
    }
  };
}

/** Restores the initial state (tests). */
export function resetAppVersion(): void {
  clearTimeout(retry);
  touched = false;
  keepers.clear();
  useAppVersion.setState(useAppVersion.getInitialState(), true);
}
