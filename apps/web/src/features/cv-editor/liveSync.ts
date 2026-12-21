/** Timing for polling the current CV version while the editor is visible. */
export interface LiveSyncTiming {
  /** Normal polling interval while visible and online. */
  pollMs: number;
  /** Backoff delays (ms) when offline or after consecutive network/server errors. */
  backoffMs: readonly number[];
}

export const defaultLiveSyncTiming: LiveSyncTiming = {
  pollMs: 2_000,
  backoffMs: [5_000, 10_000, 20_000, 30_000],
};

/** Mutable timing hook so component tests can run fast without fake timers. */
export const liveSyncTiming: LiveSyncTiming = {
  ...defaultLiveSyncTiming,
};

export function resetLiveSyncTiming(): void {
  liveSyncTiming.pollMs = defaultLiveSyncTiming.pollMs;
  liveSyncTiming.backoffMs = defaultLiveSyncTiming.backoffMs;
}

export type PollOutcome = 'unchanged' | 'updated' | 'conflict' | 'error' | 'skipped';

/** Computes the next wait duration based on online status and consecutive failures. */
export function nextPollDelay(
  failures: number,
  online: boolean,
  timing: LiveSyncTiming = liveSyncTiming,
): number {
  if (online && failures === 0) {
    return timing.pollMs;
  }

  const index = Math.min(Math.max(failures, 1) - 1, timing.backoffMs.length - 1);
  return timing.backoffMs[index] ?? timing.pollMs;
}

/**
 * Polls `check` every 2 seconds while the page is visible (including when unfocused on a second
 * screen). Pauses completely when the page is hidden, backs off when offline or failing, and checks
 * right away when the page becomes visible or comes back online.
 */
export function startLiveSync(check: (signal: AbortSignal) => Promise<PollOutcome>): () => void {
  let stopped = false;
  let running = false;
  let failures = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let controller: AbortController | undefined;

  const isVisible = () => typeof document === 'undefined' || document.visibilityState !== 'hidden';
  const isOnline = () => typeof navigator === 'undefined' || navigator.onLine;

  const clearTimer = () => {
    clearTimeout(timer);
    timer = undefined;
  };

  const schedule = () => {
    clearTimer();
    if (stopped || !isVisible()) {
      return;
    }

    const delay = nextPollDelay(failures, isOnline());
    timer = setTimeout(() => {
      void tick();
    }, delay);
  };

  const tick = async () => {
    if (stopped || running || !isVisible()) {
      return;
    }

    if (!isOnline()) {
      failures = Math.max(failures, 1);
      schedule();
      return;
    }

    running = true;
    clearTimer();
    const active = new AbortController();
    controller = active;
    try {
      const outcome = await check(active.signal);
      if (outcome === 'error') {
        failures++;
      } else {
        failures = 0;
      }
    } catch {
      if (!active.signal.aborted) {
        failures++;
      }
    } finally {
      running = false;
      controller = undefined;
      schedule();
    }
  };

  const onVisibilityChange = () => {
    if (!isVisible()) {
      clearTimer();
      controller?.abort();
    } else {
      void tick();
    }
  };

  const onOnline = () => {
    failures = 0;
    if (isVisible()) {
      void tick();
    }
  };

  const onOffline = () => {
    failures = Math.max(failures, 1);
    schedule();
  };

  document.addEventListener('visibilitychange', onVisibilityChange);
  window.addEventListener('online', onOnline);
  window.addEventListener('offline', onOffline);
  schedule();

  return () => {
    stopped = true;
    clearTimer();
    controller?.abort();
    document.removeEventListener('visibilitychange', onVisibilityChange);
    window.removeEventListener('online', onOnline);
    window.removeEventListener('offline', onOffline);
  };
}
