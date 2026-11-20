/**
 * Runs `action` once calls have stopped for `ms` (SPA re-rendering), but at least every `maxWait` on
 * pages that never stop changing. `cancel` drops a pending run (the content script was invalidated).
 */
export function debounce(action: () => void, ms: number, maxWait: number) {
  let timer: ReturnType<typeof setTimeout> | undefined;
  let first: number | undefined;

  const cancel = () => {
    clearTimeout(timer);
    timer = undefined;
    first = undefined;
  };

  const run = () => {
    const now = Date.now();
    first ??= now;
    clearTimeout(timer);
    timer = setTimeout(
      () => {
        cancel();
        action();
      },
      Math.max(0, Math.min(ms, first + maxWait - now)),
    );
  };

  return { run, cancel };
}
