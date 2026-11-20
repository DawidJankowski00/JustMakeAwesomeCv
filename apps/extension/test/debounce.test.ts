import { afterEach, describe, expect, it, vi } from 'vitest';
import { debounce } from '../src/content/debounce';

describe('debounce of page updates', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it('runs once the page is quiet, and at least every maxWait while it keeps changing', () => {
    vi.useFakeTimers();
    const action = vi.fn();
    const update = debounce(action, 300, 1000);

    for (let i = 0; i < 5; i++) {
      update.run();
      vi.advanceTimersByTime(200);
    }

    // Changing for 1000 ms: one run at maxWait, without waiting for quiet.
    expect(action).toHaveBeenCalledOnce();
    update.run();
    vi.advanceTimersByTime(299);
    expect(action).toHaveBeenCalledOnce();
    vi.advanceTimersByTime(1);
    expect(action).toHaveBeenCalledTimes(2);
  });

  it('drops a pending run when cancelled (the content script was invalidated)', () => {
    vi.useFakeTimers();
    const action = vi.fn();
    const update = debounce(action, 300, 1000);

    update.run();
    update.cancel();
    vi.advanceTimersByTime(2000);

    expect(action).not.toHaveBeenCalled();
  });
});
