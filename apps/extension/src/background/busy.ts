let running = 0;

/** Counts the work as running until it ends (a reload of the extension would cut it off). */
export async function track<T>(work: Promise<T>): Promise<T> {
  running += 1;
  try {
    return await work;
  } finally {
    running -= 1;
  }
}

export const isWorking = () => running > 0;
