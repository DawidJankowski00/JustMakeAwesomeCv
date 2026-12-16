/** Extension versions: one to four numbers, as Chrome accepts them. */
const VERSION = /^\d{1,5}(\.\d{1,5}){0,3}$/;

/** Whether `candidate` is a newer version than `current`; false when either is not a version. */
export function isNewer(candidate: string, current: string): boolean {
  if (!VERSION.test(candidate) || !VERSION.test(current)) {
    return false;
  }

  const [left, right] = [candidate, current].map((text) => text.split('.').map(Number));
  for (let index = 0; index < 4; index += 1) {
    const difference = (left?.[index] ?? 0) - (right?.[index] ?? 0);
    if (difference !== 0) {
      return difference > 0;
    }
  }

  return false;
}
